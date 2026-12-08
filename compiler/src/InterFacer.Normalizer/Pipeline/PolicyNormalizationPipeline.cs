using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Models;

namespace InterFacer.Normalizer.Pipeline;

/// <summary>
/// 동일 상품 패키지에 이미 컴파일되어 있는 기존 버전들의 컨텍스트 (다중 버전 병합 및 Flat Anchor+Delta 산출용).
/// </summary>
public sealed class ExistingProductPackageContext
{
    public ProductManifestDocument? ExistingManifest { get; init; }
    public Dictionary<string, ClausesDocument> ClausesByVersionId { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, PolicyMetadataDocument> MetadatasByVersionId { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>
/// 6-Stage 약관 정규화 및 계약 메뉴판 컴파일 오케스트레이터.
/// - 다중 판매기간 버전 병합(기존 product_manifest.json 보존 + effectiveTo 자동 마감)
/// - 세대별 Anchor Base(clauses.json) + 세대 내 Flat Delta(delta_clauses.json) 지원
/// - 직전 버전 대비 개정 경계 diffFromPrevious 자동 산출
/// </summary>
public sealed class PolicyNormalizationPipeline
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IDocumentSourceExtractor _sourceExtractor;
    private readonly IClauseDecomposer _clauseDecomposer;
    private readonly IStatuteCitationExtractor _statuteExtractor;
    private readonly IRuleMarkerExtractor _ruleMarkerExtractor;
    private readonly ITagAndIssueMapper _tagAndIssueMapper;
    private readonly IContractMenuCompiler _menuCompiler;
    private readonly PolicyVersionDiffGenerator _diffGenerator;

    public PolicyNormalizationPipeline(
        IDocumentSourceExtractor sourceExtractor,
        IClauseDecomposer clauseDecomposer,
        IStatuteCitationExtractor statuteExtractor,
        IRuleMarkerExtractor ruleMarkerExtractor,
        ITagAndIssueMapper tagAndIssueMapper,
        IContractMenuCompiler menuCompiler,
        PolicyVersionDiffGenerator? diffGenerator = null)
    {
        _sourceExtractor = sourceExtractor;
        _clauseDecomposer = clauseDecomposer;
        _statuteExtractor = statuteExtractor;
        _ruleMarkerExtractor = ruleMarkerExtractor;
        _tagAndIssueMapper = tagAndIssueMapper;
        _menuCompiler = menuCompiler;
        _diffGenerator = diffGenerator ?? new PolicyVersionDiffGenerator();
    }

    public NormalizedPolicyPackage Execute(
        RawPolicySourceDocument rawSource,
        MasterTemplatePack masterPack,
        IReadOnlyList<PolicyMetadataDocument>? existingOtherVersionMetadatas = null,
        ExistingProductPackageContext? existingProductContext = null)
    {
        // Stage N1: 규범 계약 영역 및 용어 정의 영역만 통과 (비규범 안내·분쟁사례·부록 필터링)
        var (normativeBlocks, filteredCount) = _sourceExtractor.FilterNormativeBlocks(rawSource);

        // Stage N2: 판단 완결 단위 조항 구성 및 Breadcrumb / 상위 리드문 상속
        var clauses = normativeBlocks
            .Select(b => _clauseDecomposer.ComposeClause(b))
            .ToList();

        // Stage N3a: 외부 법령·시행령·규칙·고시 인용 추출 및 역색인 생성
        var (externalRefs, clauseToStatuteIds) = _statuteExtractor.ExtractCitations(rawSource.VersionId, clauses);

        // Stage N3b: KCD 코드, 단서('다만') 단락평가 마커 및 면책 적용 범위(EncounterWide / ItemSpecific) 추출
        var clauseToKcd = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var clauseToExclusionMode = new Dictionary<string, string>(StringComparer.Ordinal);
        var clauseToExclusionScope = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var clause in clauses)
        {
            clauseToKcd[clause.ClauseId] = _ruleMarkerExtractor.ExtractKcdCodes(clause.Text);
            clauseToExclusionMode[clause.ClauseId] = _ruleMarkerExtractor.DetermineExclusionMode(clause.ClauseRole, clause.Text, clause.ParentLeadText);
            clauseToExclusionScope[clause.ClauseId] = _ruleMarkerExtractor.DetermineExclusionScope(clause.ClauseRole, clause.Text);
        }

        // Stage N4: 마스터 템플릿 규칙 기반 자동 3-Layer 태깅·시트 단일 매핑·자동 링킹·실무 쟁점 생성
        var bookmarks = _tagAndIssueMapper.BuildBookmarkGuides(
            rawSource,
            normativeBlocks,
            clauses,
            clauseToKcd,
            clauseToExclusionMode,
            clauseToExclusionScope,
            clauseToStatuteIds,
            masterPack);

        var lexiconCandidates = _tagAndIssueMapper.CollectNewLexiconCandidates(
            rawSource,
            masterPack.LexiconTemplate);

        var statuteCandidates = _statuteExtractor.CollectNewStatuteCandidates(
            rawSource,
            externalRefs,
            masterPack.StatuteTemplate);

        var currentScopeIds = rawSource.Scopes
            .Select(s => s.ScopeId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var currentVersionEntry = new PolicyVersionEntry
        {
            VersionId = rawSource.VersionId,
            EffectiveFrom = rawSource.EffectiveFrom,
            EffectiveTo = string.IsNullOrWhiteSpace(rawSource.EffectiveTo) ? null : rawSource.EffectiveTo.Trim(),
            PreviousVersionId = string.IsNullOrWhiteSpace(rawSource.PreviousVersionId) ? null : rawSource.PreviousVersionId.Trim(),
            BaseVersionId = string.IsNullOrWhiteSpace(rawSource.BaseVersionId) ? null : rawSource.BaseVersionId.Trim(),
            GenerationLabel = string.IsNullOrWhiteSpace(rawSource.GenerationLabel) ? null : rawSource.GenerationLabel.Trim(),
            ScopeIds = currentScopeIds
        };

        var manifest = BuildMergedManifest(rawSource, currentVersionEntry, existingProductContext?.ExistingManifest);

        var clausesDoc = new ClausesDocument
        {
            VersionId = rawSource.VersionId,
            Clauses = clauses
        };

        // Flat Anchor + Delta 계산 (baseVersionId가 지정된 경우 항상 단일 Anchor 기준 1단계 델타)
        ClauseDeltaDocument? clauseDelta = null;
        ClausesDocument? anchorClauses = null;
        if (!string.IsNullOrWhiteSpace(currentVersionEntry.BaseVersionId))
        {
            var baseId = currentVersionEntry.BaseVersionId;
            if (string.Equals(baseId, currentVersionEntry.VersionId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"[Anchor 오류] 버전 '{currentVersionEntry.VersionId}'의 baseVersionId가 자기 자신을 가리킬 수 없습니다.");
            }

            var anchorEntry = manifest.Versions.FirstOrDefault(v =>
                string.Equals(v.VersionId, baseId, StringComparison.Ordinal));
            if (anchorEntry is not null && !string.IsNullOrWhiteSpace(anchorEntry.BaseVersionId))
            {
                throw new InvalidOperationException(
                    $"[체이닝 금지 위반] 버전 '{currentVersionEntry.VersionId}'의 baseVersionId '{baseId}'가 또 다른 Delta 버전(base='{anchorEntry.BaseVersionId}')입니다. 항상 세대 Anchor Base 버전을 직접 지정하십시오.");
            }

            if (existingProductContext is null ||
                !existingProductContext.ClausesByVersionId.TryGetValue(baseId, out anchorClauses))
            {
                throw new InvalidOperationException(
                    $"[Anchor 누락] 버전 '{currentVersionEntry.VersionId}'가 참조하는 Anchor Base 버전 '{baseId}'를 찾을 수 없습니다. 먼저 Anchor 버전을 컴파일하십시오.");
            }

            clauseDelta = _diffGenerator.BuildFlatDelta(
                currentVersionEntry.VersionId,
                baseId,
                anchorClauses,
                clausesDoc);
        }

        // 직전 버전 탐색 및 diffFromPrevious 자동 산출
        var mergedCurrentEntry = manifest.Versions.First(v =>
            string.Equals(v.VersionId, currentVersionEntry.VersionId, StringComparison.Ordinal));
        var previousEntry = ResolvePreviousVersionEntry(manifest, mergedCurrentEntry);

        ClausesDocument? prevClauses = null;
        PolicyMetadataDocument? prevMeta = null;
        if (previousEntry is not null && existingProductContext is not null)
        {
            existingProductContext.ClausesByVersionId.TryGetValue(previousEntry.VersionId, out prevClauses);
            existingProductContext.MetadatasByVersionId.TryGetValue(previousEntry.VersionId, out prevMeta);
        }

        var tempMeta = new PolicyMetadataDocument
        {
            VersionId = rawSource.VersionId,
            ClauseBookmarks = bookmarks,
            DiffFromPrevious = new List<VersionDiffEntry>()
        };

        var diffFromPrevious = _diffGenerator.BuildDiffFromPrevious(
            mergedCurrentEntry,
            clausesDoc,
            tempMeta,
            previousEntry,
            prevClauses,
            prevMeta,
            rawSource.VersionDiffSummaries);

        var metadataDoc = new PolicyMetadataDocument
        {
            VersionId = rawSource.VersionId,
            ClauseBookmarks = bookmarks,
            DiffFromPrevious = diffFromPrevious
        };

        // Stage N5: 해당 계약의 모든 버전 metadata 합집합으로 계약 전용 런타임 active_menu.json 컴파일
        var allMetadatas = new List<PolicyMetadataDocument> { metadataDoc };
        var seenMetaVersionIds = new HashSet<string>(StringComparer.Ordinal) { metadataDoc.VersionId };

        if (existingOtherVersionMetadatas != null)
        {
            foreach (var m in existingOtherVersionMetadatas)
            {
                if (seenMetaVersionIds.Add(m.VersionId))
                {
                    allMetadatas.Add(m);
                }
            }
        }

        if (existingProductContext != null)
        {
            foreach (var m in existingProductContext.MetadatasByVersionId.Values)
            {
                if (seenMetaVersionIds.Add(m.VersionId))
                {
                    allMetadatas.Add(m);
                }
            }
        }

        var activeMenu = _menuCompiler.CompileActiveMenu(manifest, allMetadatas, masterPack);

        return new NormalizedPolicyPackage
        {
            InsurerId = rawSource.InsurerId,
            ProductId = rawSource.ProductId,
            Manifest = manifest,
            ActiveMenu = activeMenu,
            Clauses = clausesDoc,
            ClauseDelta = clauseDelta,
            AnchorClauses = anchorClauses,
            Metadata = metadataDoc,
            ExternalReferences = externalRefs,
            LexiconCandidates = lexiconCandidates,
            StatuteCandidates = statuteCandidates,
            FilteredNonNormativeBlockCount = filteredCount
        };
    }

    public void SavePackage(
        NormalizedPolicyPackage package,
        string policiesRootPath,
        string lexiconCandidatesPath,
        string? statuteCandidatesPath = null)
    {
        var productDir = Path.Combine(policiesRootPath, package.InsurerId, package.ProductId);
        var versionDir = Path.Combine(productDir, "versions", package.Clauses.VersionId);

        Directory.CreateDirectory(productDir);
        Directory.CreateDirectory(versionDir);

        var lexDir = Path.GetDirectoryName(lexiconCandidatesPath);
        if (!string.IsNullOrWhiteSpace(lexDir))
        {
            Directory.CreateDirectory(lexDir);
        }

        File.WriteAllText(
            Path.Combine(productDir, "product_manifest.json"),
            JsonSerializer.Serialize(package.Manifest, WriteOptions));

        File.WriteAllText(
            Path.Combine(productDir, "active_menu.json"),
            JsonSerializer.Serialize(package.ActiveMenu, WriteOptions));

        var clausesPath = Path.Combine(versionDir, "clauses.json");
        var deltaPath = Path.Combine(versionDir, "delta_clauses.json");

        if (package.ClauseDelta is not null)
        {
            File.WriteAllText(
                deltaPath,
                JsonSerializer.Serialize(package.ClauseDelta, WriteOptions));

            if (File.Exists(clausesPath))
            {
                File.Delete(clausesPath);
            }
        }
        else
        {
            File.WriteAllText(
                clausesPath,
                JsonSerializer.Serialize(package.Clauses, WriteOptions));

            if (File.Exists(deltaPath))
            {
                File.Delete(deltaPath);
            }
        }

        File.WriteAllText(
            Path.Combine(versionDir, "metadata.json"),
            JsonSerializer.Serialize(package.Metadata, WriteOptions));

        File.WriteAllText(
            Path.Combine(versionDir, "external_refs.json"),
            JsonSerializer.Serialize(package.ExternalReferences, WriteOptions));

        File.WriteAllText(
            lexiconCandidatesPath,
            JsonSerializer.Serialize(package.LexiconCandidates, WriteOptions));

        if (!string.IsNullOrWhiteSpace(statuteCandidatesPath))
        {
            var statDir = Path.GetDirectoryName(statuteCandidatesPath);
            if (!string.IsNullOrWhiteSpace(statDir))
            {
                Directory.CreateDirectory(statDir);
            }

            File.WriteAllText(
                statuteCandidatesPath,
                JsonSerializer.Serialize(package.StatuteCandidates, WriteOptions));
        }
    }

    private static ProductManifestDocument BuildMergedManifest(
        RawPolicySourceDocument rawSource,
        PolicyVersionEntry currentVersion,
        ProductManifestDocument? existingManifest)
    {
        var mergedAliases = new List<string>();
        if (existingManifest is not null)
        {
            mergedAliases.AddRange(existingManifest.Aliases);
        }
        mergedAliases.AddRange(rawSource.Aliases);
        mergedAliases = mergedAliases
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // Scopes 병합: 기존 세대 스코프 보존 + 현재 버전 스코프 갱신/추가
        var scopeMap = new Dictionary<string, PolicyScopeDefinition>(StringComparer.Ordinal);
        if (existingManifest is not null)
        {
            foreach (var existingScope in existingManifest.Scopes)
            {
                scopeMap[existingScope.ScopeId] = new PolicyScopeDefinition
                {
                    ScopeId = existingScope.ScopeId,
                    ScopeType = existingScope.ScopeType,
                    DisplayName = existingScope.DisplayName,
                    IsMandatory = existingScope.IsMandatory,
                    Prerequisites = existingScope.Prerequisites.ToList()
                };
            }
        }

        foreach (var rawScope in rawSource.Scopes)
        {
            scopeMap[rawScope.ScopeId] = new PolicyScopeDefinition
            {
                ScopeId = rawScope.ScopeId,
                ScopeType = rawScope.ScopeType,
                DisplayName = rawScope.DisplayName,
                IsMandatory = rawScope.IsMandatory,
                Prerequisites = new List<ScopePrerequisiteRule>()
            };
        }

        // Versions 병합: 기존 버전 보존 + 현재 버전 갱신/추가 후 EffectiveFrom 오름차순 정렬
        var versionMap = new Dictionary<string, PolicyVersionEntry>(StringComparer.Ordinal);
        if (existingManifest is not null)
        {
            foreach (var v in existingManifest.Versions)
            {
                versionMap[v.VersionId] = new PolicyVersionEntry
                {
                    VersionId = v.VersionId,
                    EffectiveFrom = v.EffectiveFrom,
                    EffectiveTo = string.IsNullOrWhiteSpace(v.EffectiveTo) ? null : v.EffectiveTo.Trim(),
                    PreviousVersionId = string.IsNullOrWhiteSpace(v.PreviousVersionId) ? null : v.PreviousVersionId.Trim(),
                    BaseVersionId = string.IsNullOrWhiteSpace(v.BaseVersionId) ? null : v.BaseVersionId.Trim(),
                    GenerationLabel = string.IsNullOrWhiteSpace(v.GenerationLabel) ? null : v.GenerationLabel.Trim(),
                    ScopeIds = v.ScopeIds.ToList()
                };
            }
        }

        versionMap[currentVersion.VersionId] = currentVersion;

        var orderedVersions = versionMap.Values
            .OrderBy(v => v.EffectiveFrom, StringComparer.Ordinal)
            .ThenBy(v => v.VersionId, StringComparer.Ordinal)
            .ToList();

        // 날짜순 체인 정합화:
        // 1) 앞 버전의 effectiveTo가 비어(null) 있거나, 새로 삽입된 중간 버전의 effectiveFrom과 겹치면(prevTo >= nextFrom)
        //    앞 버전의 effectiveTo를 (다음 버전 effectiveFrom - 1일)로 자동 재조정
        // 2) previousVersionId 체인도 날짜순 직전 버전으로 자동 정합화
        for (var i = 0; i < orderedVersions.Count - 1; i++)
        {
            var curr = orderedVersions[i];
            var next = orderedVersions[i + 1];

            if (DateOnly.TryParseExact(next.EffectiveFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var nextFrom))
            {
                var needsAutoTrim = string.IsNullOrWhiteSpace(curr.EffectiveTo);
                if (!needsAutoTrim &&
                    DateOnly.TryParseExact(curr.EffectiveTo, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var currTo) &&
                    currTo >= nextFrom)
                {
                    // 새로 삽입된 버전(currentVersion) 바로 앞 버전이거나 기존 구간이 후속 버전과 겹치는 경우 자동 단축
                    if (string.Equals(next.VersionId, currentVersion.VersionId, StringComparison.Ordinal) ||
                        string.Equals(curr.VersionId, currentVersion.VersionId, StringComparison.Ordinal))
                    {
                        needsAutoTrim = true;
                    }
                }

                if (needsAutoTrim)
                {
                    var expectedEnd = nextFrom.AddDays(-1);
                    if (DateOnly.TryParseExact(curr.EffectiveFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var currFrom) &&
                        expectedEnd >= currFrom)
                    {
                        curr.EffectiveTo = expectedEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    }
                }
            }

            next.PreviousVersionId = curr.VersionId;
        }

        if (orderedVersions.Count > 0)
        {
            orderedVersions[0].PreviousVersionId = null;
        }

        var customTags = existingManifest?.CustomTagExtensions.ToList() ?? new List<TagDefinition>();

        return new ProductManifestDocument
        {
            ContractGroupId = rawSource.ContractGroupId,
            DomainId = rawSource.DomainId,
            DisplayName = rawSource.DisplayName,
            Aliases = mergedAliases,
            Scopes = scopeMap.Values.ToList(),
            Versions = orderedVersions,
            CustomTagExtensions = customTags
        };
    }

    private static PolicyVersionEntry? ResolvePreviousVersionEntry(
        ProductManifestDocument manifest,
        PolicyVersionEntry currentVersion)
    {
        if (!string.IsNullOrWhiteSpace(currentVersion.PreviousVersionId))
        {
            var explicitPrev = manifest.Versions.FirstOrDefault(v =>
                string.Equals(v.VersionId, currentVersion.PreviousVersionId, StringComparison.Ordinal) &&
                !string.Equals(v.VersionId, currentVersion.VersionId, StringComparison.Ordinal));
            if (explicitPrev is not null)
            {
                return explicitPrev;
            }
        }

        var idx = manifest.Versions.FindIndex(v =>
            string.Equals(v.VersionId, currentVersion.VersionId, StringComparison.Ordinal));
        return idx > 0 ? manifest.Versions[idx - 1] : null;
    }
}
