using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using InterFacer.Normalizer.Models;
using InterFacer.Normalizer.Options;
using InterFacer.Normalizer.Pipeline;
using InterFacer.Normalizer.Validation;

Console.OutputEncoding = Encoding.UTF8;

var workspaceRoot = ResolveWorkspaceRoot();
var cli = ParseCliArguments(args);

var appSettingsPath = !string.IsNullOrWhiteSpace(cli.AppSettingsPath)
    ? Path.GetFullPath(cli.AppSettingsPath)
    : Path.Combine(AppContext.BaseDirectory, "appsettings.json");

if (!File.Exists(appSettingsPath))
{
    Console.Error.WriteLine($"[오류] 설정 파일을 찾을 수 없습니다: {appSettingsPath}");
    return 1;
}

var appSettings = JsonSerializer.Deserialize<AppSettingsRoot>(File.ReadAllText(appSettingsPath))
                  ?? throw new InvalidOperationException("appsettings.json 파싱 실패");
var opt = appSettings.Normalizer;

string ResolvePath(string relativeOrAbs) =>
    Path.IsPathRooted(relativeOrAbs) ? relativeOrAbs : Path.Combine(workspaceRoot, relativeOrAbs);

var sourcePath = ResolvePath(!string.IsNullOrWhiteSpace(cli.SourceFilePath) ? cli.SourceFilePath : opt.SourceFilePath);
var goldenPath = !string.IsNullOrWhiteSpace(cli.GoldenQueriesPath)
    ? ResolvePath(cli.GoldenQueriesPath)
    : ResolvePath(opt.GoldenQueriesFilePath);
var templateDir = Path.Combine(ResolvePath(opt.TemplatesRootPath), opt.DomainId);

Console.WriteLine("=========================================================================");
Console.WriteLine(" InterFacer.Normalizer — 약관 정규화 · 시트 단일 매핑 · 메뉴판 컴파일러");
Console.WriteLine("=========================================================================");
Console.WriteLine($"- 작업 루트          : {workspaceRoot}");
Console.WriteLine($"- 도메인 공통 템플릿 : {templateDir} (정규화 기준 & 런타임 공동 참조)");
Console.WriteLine($"- 순수 원문 소스     : {sourcePath}");
Console.WriteLine();

var statuteTemplatePath = Path.Combine(templateDir, "master_statute_template.json");
var factCollectionSchemaPath = Path.Combine(templateDir, "fact_collection_schema.json");
var tagRoutingExamplesPath = Path.Combine(templateDir, "tag_routing_examples.json");
var masterPack = new MasterTemplatePack
{
    TagTemplate = LoadJson<MasterTagTemplateDocument>(Path.Combine(templateDir, "master_tag_template.json")),
    LexiconTemplate = LoadJson<MasterLexiconTemplateDocument>(Path.Combine(templateDir, "master_lexicon_template.json")),
    SheetFieldTemplate = LoadJson<SheetFieldTemplateDocument>(Path.Combine(templateDir, "sheet_field_template.json")),
    IssueTemplate = LoadJson<MasterIssueTemplateDocument>(Path.Combine(templateDir, "master_issue_template.json")),
    StatuteTemplate = File.Exists(statuteTemplatePath)
        ? LoadJson<MasterStatuteTemplateDocument>(statuteTemplatePath)
        : new MasterStatuteTemplateDocument { DomainId = opt.DomainId },
    FactCollectionSchema = File.Exists(factCollectionSchemaPath)
        ? LoadJson<FactCollectionSchemaDocument>(factCollectionSchemaPath)
        : null,
    TagRoutingExamples = File.Exists(tagRoutingExamplesPath)
        ? LoadJson<TagRoutingExamplesDocument>(tagRoutingExamplesPath)
        : null,
    TemplateDirectoryPath = templateDir
};
var rulesConfig = LoadJson<NormalizationRulesConfig>(Path.Combine(templateDir, "normalization_rules.json"));

var sourceExtractor = new JsonDocumentSourceExtractor();
var clauseDecomposer = new ClauseDecompositionService();
var statuteExtractor = new StatuteCitationExtractor(rulesConfig);
var ruleMarkerExtractor = new RuleMarkerExtractor(rulesConfig);
var semanticAnnotator = new OptionalLlmClauseAnnotator(rulesConfig, workspaceRoot);
var tagAndIssueMapper = new DomainTagAndIssueMapper(rulesConfig, semanticAnnotator);
var menuCompiler = new ContractMenuCompiler(rulesConfig);

var pipeline = new PolicyNormalizationPipeline(
    sourceExtractor,
    clauseDecomposer,
    statuteExtractor,
    ruleMarkerExtractor,
    tagAndIssueMapper,
    menuCompiler);

var rawSource = sourceExtractor.LoadSource(sourcePath);
ApplyCliOverrides(rawSource, cli);

var policiesRoot = ResolvePath(opt.PoliciesRootPath);
var existingContext = LoadExistingProductContext(
    policiesRoot,
    rawSource.InsurerId,
    rawSource.ProductId,
    rawSource.VersionId);
var siblingMetadatas = existingContext.MetadatasByVersionId.Values.ToList();

var package = pipeline.Execute(rawSource, masterPack, siblingMetadatas, existingContext);

var resolvedStatuteCandidatesPath = !string.IsNullOrWhiteSpace(opt.StatuteCandidatesOutputPath)
    ? ResolvePath(opt.StatuteCandidatesOutputPath)
    : null;

var validator = new PolicyPackageValidator(rulesConfig);
var (isValid, guardrailVerified, errors, checkSummary) = validator.Validate(rawSource, package, masterPack, siblingMetadatas);

Console.WriteLine("[1] 무결성·시트 매핑·불용 태그 소거·화이트리스트·다중버전 검증 (Integrity & Guardrail)");
foreach (var kv in checkSummary)
{
    Console.WriteLine($"  - {kv.Key,-28}: {kv.Value}");
}

if (!isValid)
{
    Console.WriteLine("  [실패] 무결성 오류가 발견되었습니다 (패키지 저장 중단):");
    foreach (var err in errors)
    {
        Console.WriteLine($"    * {err}");
    }
    return 2;
}

pipeline.SavePackage(
    package,
    policiesRoot,
    ResolvePath(opt.LexiconCandidatesOutputPath),
    resolvedStatuteCandidatesPath);

Console.WriteLine("  => 결과: PASS (오류 0건)");
Console.WriteLine();

Console.WriteLine("[2] 외부 법령·시행령·시행규칙·고시 인용 색인 (external_refs.json)");
foreach (var law in package.ExternalReferences.LawSummary)
{
    var provText = law.AllCitedProvisions.Count > 0
        ? string.Join(", ", law.AllCitedProvisions)
        : "(조문 미특정 일반 인용)";
    Console.WriteLine($"  - [{law.LawCategory}] {law.LawTitle} : {provText} (인용 조항 {law.CitingClauseCount}개)");
}
Console.WriteLine();

var caseResults = new List<GoldenQuerySimulationResult>();
var passedCount = 0;
var recallPercent = 100.0;

if (!cli.SkipGolden && File.Exists(goldenPath))
{
    var goldenSuite = LoadJson<GoldenQuerySuiteDocument>(goldenPath);
    var simulator = new RecallSimulator(rulesConfig);
    caseResults = simulator.RunSuite(goldenSuite, package, masterPack.SheetFieldTemplate);

    passedCount = caseResults.Count(r => r.Passed);
    recallPercent = caseResults.Count > 0
        ? Math.Round(passedCount * 100.0 / caseResults.Count, 1)
        : 100.0;

    Console.WriteLine($"[3] 순수 책갈피 리콜 & C# 최소 상담 시트 동적 조립 시뮬레이션 ({passedCount}/{caseResults.Count} 통과, {recallPercent}%)");
    foreach (var res in caseResults)
    {
        var statusMark = res.Passed ? "PASS" : "FAIL";
        Console.WriteLine($"  [{statusMark}] {res.CaseId} | 발화: \"{res.UserUtterance}\"");
        Console.WriteLine($"         선매칭 태그  : [{string.Join(", ", res.LexicalMatchedTags)}]");
        if (res.ImpliedAddedTags.Count > 0)
        {
            Console.WriteLine($"         C# 자동함의  : +[{string.Join(", ", res.ImpliedAddedTags)}]");
        }
        Console.WriteLine($"         활성 조항    : [{string.Join(", ", res.ActivatedClauseIds)}]");
        Console.WriteLine($"         조립 시트칸  : [{string.Join(", ", res.AssembledSheetFieldIds)}]");
        if (!string.IsNullOrWhiteSpace(res.TopExclusionMode))
        {
            Console.WriteLine($"         최상위 면책  : Mode={res.TopExclusionMode}, Scope={res.TopExclusionScope}");
        }
        if (!res.Passed)
        {
            Console.WriteLine($"         실패 사유    : {res.FailureReason}");
        }
    }
}
else
{
    Console.WriteLine("[3] 골든 쿼리 시뮬레이션: 건너뜀 (--skip-golden 또는 파일 미지정)");
}

var report = new ValidationAndRecallReport
{
    ValidatedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"),
    ContractGroupId = package.Manifest.ContractGroupId,
    VersionId = package.Clauses.VersionId,
    IsIntegrityValid = isValid,
    ActiveMenuGuardrailVerified = guardrailVerified,
    PrunedMasterTagIds = package.ActiveMenu.PrunedTagIds,
    IntegrityErrors = errors,
    IntegrityChecksSummary = checkSummary,
    TotalGoldenCases = caseResults.Count,
    PassedGoldenCases = passedCount,
    RecallRatePercent = recallPercent,
    CaseResults = caseResults
};

var reportPath = ResolveVersionScopedReportPath(
    ResolvePath,
    policiesRoot,
    package.InsurerId,
    package.ProductId,
    package.Clauses.VersionId,
    cli.ReportOutputPath,
    opt.ValidationReportOutputPath);
Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions
{
    WriteIndented = true,
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
}));

Console.WriteLine();
Console.WriteLine($"[완료] 계약 전용 메뉴판 저장 : {Path.Combine(policiesRoot, package.InsurerId, package.ProductId, "active_menu.json")}");
Console.WriteLine($"[완료] 검증 리포트 저장 완료 : {reportPath}");
return passedCount == caseResults.Count ? 0 : 3;

static T LoadJson<T>(string path)
{
    if (!File.Exists(path))
    {
        throw new FileNotFoundException($"필수 JSON 파일을 찾을 수 없습니다: {path}");
    }
    return JsonSerializer.Deserialize<T>(File.ReadAllText(path))
           ?? throw new InvalidOperationException($"JSON 역직렬화 실패: {path}");
}

static ExistingProductPackageContext LoadExistingProductContext(
    string policiesRoot,
    string insurerId,
    string productId,
    string currentVersionId)
{
    var productDir = Path.Combine(policiesRoot, insurerId, productId);
    ProductManifestDocument? existingManifest = null;
    var manifestPath = Path.Combine(productDir, "product_manifest.json");
    if (File.Exists(manifestPath))
    {
        existingManifest = JsonSerializer.Deserialize<ProductManifestDocument>(File.ReadAllText(manifestPath));
    }

    var clausesByVersion = new Dictionary<string, ClausesDocument>(StringComparer.Ordinal);
    var metadatasByVersion = new Dictionary<string, PolicyMetadataDocument>(StringComparer.Ordinal);
    var pendingDeltas = new List<(string VersionId, ClauseDeltaDocument Delta)>();

    var versionsDir = Path.Combine(productDir, "versions");
    if (Directory.Exists(versionsDir))
    {
        foreach (var dir in Directory.GetDirectories(versionsDir))
        {
            var verId = Path.GetFileName(dir);
            if (string.Equals(verId, currentVersionId, StringComparison.Ordinal))
            {
                continue;
            }

            var metaPath = Path.Combine(dir, "metadata.json");
            if (File.Exists(metaPath))
            {
                var meta = JsonSerializer.Deserialize<PolicyMetadataDocument>(File.ReadAllText(metaPath));
                if (meta != null)
                {
                    metadatasByVersion[verId] = meta;
                }
            }

            var clausesPath = Path.Combine(dir, "clauses.json");
            var deltaPath = Path.Combine(dir, "delta_clauses.json");
            if (File.Exists(clausesPath))
            {
                var doc = JsonSerializer.Deserialize<ClausesDocument>(File.ReadAllText(clausesPath));
                if (doc != null)
                {
                    clausesByVersion[verId] = doc;
                }
            }
            else if (File.Exists(deltaPath))
            {
                var delta = JsonSerializer.Deserialize<ClauseDeltaDocument>(File.ReadAllText(deltaPath));
                if (delta != null)
                {
                    pendingDeltas.Add((verId, delta));
                }
            }
        }

        // 2차 패스: Anchor Base(clauses.json)를 기반으로 Flat Delta 버전들을 1단계 합성 복원
        foreach (var (verId, delta) in pendingDeltas)
        {
            if (clausesByVersion.TryGetValue(delta.BaseVersionId, out var anchorDoc))
            {
                clausesByVersion[verId] = PolicyVersionDiffGenerator.ApplyDelta(anchorDoc, delta);
            }
        }
    }

    return new ExistingProductPackageContext
    {
        ExistingManifest = existingManifest,
        ClausesByVersionId = clausesByVersion,
        MetadatasByVersionId = metadatasByVersion
    };
}

static void ApplyCliOverrides(RawPolicySourceDocument rawSource, CliArguments cli)
{
    if (!string.IsNullOrWhiteSpace(cli.VersionId))
    {
        rawSource.VersionId = cli.VersionId.Trim();
    }

    if (!string.IsNullOrWhiteSpace(cli.EffectiveFrom))
    {
        rawSource.EffectiveFrom = cli.EffectiveFrom.Trim();
    }

    if (cli.HasEffectiveTo)
    {
        rawSource.EffectiveTo = string.Equals(cli.EffectiveTo, "null", StringComparison.OrdinalIgnoreCase) ||
                                string.IsNullOrWhiteSpace(cli.EffectiveTo)
            ? null
            : cli.EffectiveTo.Trim();
    }

    if (cli.HasBaseVersion)
    {
        rawSource.BaseVersionId = string.Equals(cli.BaseVersionId, "null", StringComparison.OrdinalIgnoreCase) ||
                                  string.IsNullOrWhiteSpace(cli.BaseVersionId)
            ? null
            : cli.BaseVersionId.Trim();
    }

    if (cli.HasPreviousVersion)
    {
        rawSource.PreviousVersionId = string.Equals(cli.PreviousVersionId, "null", StringComparison.OrdinalIgnoreCase) ||
                                      string.IsNullOrWhiteSpace(cli.PreviousVersionId)
            ? null
            : cli.PreviousVersionId.Trim();
    }

    if (!string.IsNullOrWhiteSpace(cli.GenerationLabel))
    {
        rawSource.GenerationLabel = cli.GenerationLabel.Trim();
    }
}

static CliArguments ParseCliArguments(string[] rawArgs)
{
    var parsed = new CliArguments();
    for (var i = 0; i < rawArgs.Length; i++)
    {
        var token = rawArgs[i];
        if (!token.StartsWith("--", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(parsed.AppSettingsPath))
            {
                parsed.AppSettingsPath = token;
            }
            continue;
        }

        switch (token.ToLowerInvariant())
        {
            case "--skip-golden":
                parsed.SkipGolden = true;
                break;
            case "--source" when i + 1 < rawArgs.Length:
                parsed.SourceFilePath = rawArgs[++i];
                break;
            case "--golden" when i + 1 < rawArgs.Length:
                parsed.GoldenQueriesPath = rawArgs[++i];
                break;
            case "--version-id" when i + 1 < rawArgs.Length:
                parsed.VersionId = rawArgs[++i];
                break;
            case "--effective-from" when i + 1 < rawArgs.Length:
                parsed.EffectiveFrom = rawArgs[++i];
                break;
            case "--effective-to" when i + 1 < rawArgs.Length:
                parsed.HasEffectiveTo = true;
                parsed.EffectiveTo = rawArgs[++i];
                break;
            case "--base-version" when i + 1 < rawArgs.Length:
                parsed.HasBaseVersion = true;
                parsed.BaseVersionId = rawArgs[++i];
                break;
            case "--previous-version" when i + 1 < rawArgs.Length:
                parsed.HasPreviousVersion = true;
                parsed.PreviousVersionId = rawArgs[++i];
                break;
            case "--generation" when i + 1 < rawArgs.Length:
                parsed.GenerationLabel = rawArgs[++i];
                break;
            case "--report" when i + 1 < rawArgs.Length:
                parsed.ReportOutputPath = rawArgs[++i];
                break;
        }
    }

    return parsed;
}

static string ResolveVersionScopedReportPath(
    Func<string, string> resolvePath,
    string policiesRoot,
    string insurerId,
    string productId,
    string versionId,
    string? cliReportPath,
    string? settingsReportPath)
{
    if (!string.IsNullOrWhiteSpace(cliReportPath))
    {
        return resolvePath(cliReportPath);
    }

    // appsettings의 ValidationReportOutputPath가 현재 컴파일 중인 versionId 폴더를 정확히 가리키면 그대로 사용,
    // --source 등으로 다른 버전을 컴파일할 때는 다른 버전의 리포트를 덮어쓰지 않도록 현재 버전 폴더로 자동 분리
    var defaultVersionReport = Path.Combine(policiesRoot, insurerId, productId, "versions", versionId, "validation_report.json");
    if (string.IsNullOrWhiteSpace(settingsReportPath))
    {
        return defaultVersionReport;
    }

    var resolved = resolvePath(settingsReportPath);
    var expectedMarker = $"{Path.DirectorySeparatorChar}versions{Path.DirectorySeparatorChar}{versionId}{Path.DirectorySeparatorChar}";
    var normalized = resolved.Replace('/', Path.DirectorySeparatorChar);
    if (normalized.Contains(expectedMarker, StringComparison.OrdinalIgnoreCase))
    {
        return resolved;
    }

    return defaultVersionReport;
}

static string ResolveWorkspaceRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir != null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "InterFacer.sln")) ||
            File.Exists(Path.Combine(dir.FullName, "WhitePaper.md")))
        {
            return dir.FullName;
        }
        dir = dir.Parent;
    }
    return Directory.GetCurrentDirectory();
}

sealed class CliArguments
{
    public string? AppSettingsPath { get; set; }
    public string? SourceFilePath { get; set; }
    public string? GoldenQueriesPath { get; set; }
    public string? VersionId { get; set; }
    public string? EffectiveFrom { get; set; }
    public bool HasEffectiveTo { get; set; }
    public string? EffectiveTo { get; set; }
    public bool HasBaseVersion { get; set; }
    public string? BaseVersionId { get; set; }
    public bool HasPreviousVersion { get; set; }
    public string? PreviousVersionId { get; set; }
    public string? GenerationLabel { get; set; }
    public string? ReportOutputPath { get; set; }
    public bool SkipGolden { get; set; }
}
