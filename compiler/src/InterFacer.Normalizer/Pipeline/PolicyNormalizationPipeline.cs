using System.Text.Encodings.Web;
using System.Text.Json;
using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Models;

namespace InterFacer.Normalizer.Pipeline;

/// <summary>
/// 6-Stage 약관 정규화 및 계약 메뉴판 컴파일 오케스트레이터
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

    public PolicyNormalizationPipeline(
        IDocumentSourceExtractor sourceExtractor,
        IClauseDecomposer clauseDecomposer,
        IStatuteCitationExtractor statuteExtractor,
        IRuleMarkerExtractor ruleMarkerExtractor,
        ITagAndIssueMapper tagAndIssueMapper,
        IContractMenuCompiler menuCompiler)
    {
        _sourceExtractor = sourceExtractor;
        _clauseDecomposer = clauseDecomposer;
        _statuteExtractor = statuteExtractor;
        _ruleMarkerExtractor = ruleMarkerExtractor;
        _tagAndIssueMapper = tagAndIssueMapper;
        _menuCompiler = menuCompiler;
    }

    public NormalizedPolicyPackage Execute(
        RawPolicySourceDocument rawSource,
        MasterTemplatePack masterPack,
        IReadOnlyList<PolicyMetadataDocument>? existingOtherVersionMetadatas = null)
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

        var manifest = new ProductManifestDocument
        {
            ContractGroupId = rawSource.ContractGroupId,
            DomainId = rawSource.DomainId,
            DisplayName = rawSource.DisplayName,
            Aliases = rawSource.Aliases.ToList(),
            Scopes = rawSource.Scopes
                .Select(s => new PolicyScopeDefinition
                {
                    ScopeId = s.ScopeId,
                    ScopeType = s.ScopeType,
                    DisplayName = s.DisplayName,
                    IsMandatory = s.IsMandatory,
                    Prerequisites = new List<ScopePrerequisiteRule>()
                })
                .ToList(),
            Versions = new List<PolicyVersionEntry>
            {
                new()
                {
                    VersionId = rawSource.VersionId,
                    EffectiveFrom = rawSource.EffectiveFrom,
                    EffectiveTo = rawSource.EffectiveTo,
                    PreviousVersionId = rawSource.PreviousVersionId
                }
            },
            CustomTagExtensions = new List<TagDefinition>()
        };

        var clausesDoc = new ClausesDocument
        {
            VersionId = rawSource.VersionId,
            Clauses = clauses
        };

        var metadataDoc = new PolicyMetadataDocument
        {
            VersionId = rawSource.VersionId,
            ClauseBookmarks = bookmarks,
            DiffFromPrevious = new List<VersionDiffEntry>()
        };

        // Stage N5: 해당 계약의 모든 버전 metadata 합집합으로 계약 전용 런타임 active_menu.json 컴파일
        var allMetadatas = new List<PolicyMetadataDocument> { metadataDoc };
        if (existingOtherVersionMetadatas != null)
        {
            allMetadatas.AddRange(existingOtherVersionMetadatas.Where(m =>
                !string.Equals(m.VersionId, metadataDoc.VersionId, StringComparison.Ordinal)));
        }

        var activeMenu = _menuCompiler.CompileActiveMenu(manifest, allMetadatas, masterPack);

        return new NormalizedPolicyPackage
        {
            InsurerId = rawSource.InsurerId,
            ProductId = rawSource.ProductId,
            Manifest = manifest,
            ActiveMenu = activeMenu,
            Clauses = clausesDoc,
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

        File.WriteAllText(
            Path.Combine(versionDir, "clauses.json"),
            JsonSerializer.Serialize(package.Clauses, WriteOptions));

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
}
