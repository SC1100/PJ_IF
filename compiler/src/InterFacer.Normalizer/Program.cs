using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using InterFacer.Normalizer.Models;
using InterFacer.Normalizer.Options;
using InterFacer.Normalizer.Pipeline;
using InterFacer.Normalizer.Validation;

Console.OutputEncoding = Encoding.UTF8;

var workspaceRoot = ResolveWorkspaceRoot();
var appSettingsPath = args.Length > 0
    ? Path.GetFullPath(args[0])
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

var templateDir = Path.Combine(ResolvePath(opt.TemplatesRootPath), opt.DomainId);

Console.WriteLine("=========================================================================");
Console.WriteLine(" InterFacer.Normalizer — 약관 정규화 · 시트 단일 매핑 · 메뉴판 컴파일러");
Console.WriteLine("=========================================================================");
Console.WriteLine($"- 작업 루트          : {workspaceRoot}");
Console.WriteLine($"- 도메인 공통 템플릿 : {templateDir} (정규화 기준 & 런타임 공동 참조)");
Console.WriteLine($"- 순수 원문 소스     : {ResolvePath(opt.SourceFilePath)}");
Console.WriteLine();

var statuteTemplatePath = Path.Combine(templateDir, "master_statute_template.json");
var factCollectionSchemaPath = Path.Combine(templateDir, "fact_collection_schema.json");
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

var rawSource = sourceExtractor.LoadSource(ResolvePath(opt.SourceFilePath));
var siblingMetadatas = LoadExistingSiblingVersionMetadatas(
    ResolvePath(opt.PoliciesRootPath),
    rawSource.InsurerId,
    rawSource.ProductId,
    rawSource.VersionId);

var package = pipeline.Execute(rawSource, masterPack, siblingMetadatas);

var resolvedStatuteCandidatesPath = !string.IsNullOrWhiteSpace(opt.StatuteCandidatesOutputPath)
    ? ResolvePath(opt.StatuteCandidatesOutputPath)
    : null;

pipeline.SavePackage(
    package,
    ResolvePath(opt.PoliciesRootPath),
    ResolvePath(opt.LexiconCandidatesOutputPath),
    resolvedStatuteCandidatesPath);

var validator = new PolicyPackageValidator(rulesConfig);
var (isValid, guardrailVerified, errors, checkSummary) = validator.Validate(rawSource, package, masterPack);

Console.WriteLine("[1] 무결성·시트 매핑·불용 태그 소거·화이트리스트 검증 (Integrity & Guardrail)");
foreach (var kv in checkSummary)
{
    Console.WriteLine($"  - {kv.Key,-28}: {kv.Value}");
}

if (!isValid)
{
    Console.WriteLine("  [실패] 무결성 오류가 발견되었습니다:");
    foreach (var err in errors)
    {
        Console.WriteLine($"    * {err}");
    }
    return 2;
}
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

// Stage N6b: 업로드된 공통 템플릿(sheet_field_template, normalization_rules)과 계약 패키지(active_menu.json, metadata.json) 공동 참조 시뮬레이션
var goldenSuite = LoadJson<GoldenQuerySuiteDocument>(ResolvePath(opt.GoldenQueriesFilePath));
var simulator = new RecallSimulator(rulesConfig);
var caseResults = simulator.RunSuite(goldenSuite, package, masterPack.SheetFieldTemplate);

var passedCount = caseResults.Count(r => r.Passed);
var recallPercent = caseResults.Count > 0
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

var reportPath = ResolvePath(opt.ValidationReportOutputPath);
Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions
{
    WriteIndented = true,
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
}));

Console.WriteLine();
Console.WriteLine($"[완료] 계약 전용 메뉴판 저장 : {Path.Combine(ResolvePath(opt.PoliciesRootPath), package.InsurerId, package.ProductId, "active_menu.json")}");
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

static List<PolicyMetadataDocument> LoadExistingSiblingVersionMetadatas(
    string policiesRoot,
    string insurerId,
    string productId,
    string currentVersionId)
{
    var list = new List<PolicyMetadataDocument>();
    var versionsDir = Path.Combine(policiesRoot, insurerId, productId, "versions");
    if (!Directory.Exists(versionsDir)) return list;

    foreach (var dir in Directory.GetDirectories(versionsDir))
    {
        var verId = Path.GetFileName(dir);
        if (string.Equals(verId, currentVersionId, StringComparison.Ordinal)) continue;

        var metaPath = Path.Combine(dir, "metadata.json");
        if (File.Exists(metaPath))
        {
            var meta = JsonSerializer.Deserialize<PolicyMetadataDocument>(File.ReadAllText(metaPath));
            if (meta != null) list.Add(meta);
        }
    }

    return list;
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
