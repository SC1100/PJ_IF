using System.Text.Json.Serialization;

namespace InterFacer.Core.Models;

// =========================================================================
// 1. 도메인 공통 템플릿 모델 (data/templates/<domainId>/)
// =========================================================================

public sealed class DomainMasterTemplates
{
    public string DomainId { get; init; } = string.Empty;
    public SheetFieldTemplateDocument SheetFieldTemplate { get; init; } = new();
    public MasterIssueTemplateDocument MasterIssueTemplate { get; init; } = new();
    public MasterStatuteTemplateDocument MasterStatuteTemplate { get; init; } = new();
    public NormalizationRulesDocument NormalizationRules { get; init; } = new();
    public FactCollectionSchemaDocument? FactCollectionSchema { get; init; }
    public TagRoutingExamplesDocument? TagRoutingExamples { get; init; }

    [JsonIgnore]
    public IReadOnlyDictionary<string, SheetFieldTemplateItem> SheetFieldsById { get; init; } =
        new Dictionary<string, SheetFieldTemplateItem>(StringComparer.Ordinal);

    [JsonIgnore]
    public IReadOnlyDictionary<string, IssuePlaybookTemplate> IssuePlaybooksById { get; init; } =
        new Dictionary<string, IssuePlaybookTemplate>(StringComparer.Ordinal);

    [JsonIgnore]
    public IReadOnlyDictionary<string, StatuteDictionaryEntry> StatuteEntriesById { get; init; } =
        new Dictionary<string, StatuteDictionaryEntry>(StringComparer.Ordinal);
}

public sealed class MasterStatuteTemplateDocument
{
    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("entries")]
    public List<StatuteDictionaryEntry> Entries { get; set; } = new();
}

public sealed class StatuteDictionaryEntry
{
    [JsonPropertyName("statuteRefId")]
    public string StatuteRefId { get; set; } = string.Empty;

    [JsonPropertyName("lawTitle")]
    public string LawTitle { get; set; } = string.Empty;

    [JsonPropertyName("lawCategory")]
    public string LawCategory { get; set; } = string.Empty;

    [JsonPropertyName("provisions")]
    public List<string> Provisions { get; set; } = new();

    [JsonPropertyName("contentText")]
    public string ContentText { get; set; } = string.Empty;

    [JsonPropertyName("checkPointNote")]
    public string? CheckPointNote { get; set; }

    [JsonPropertyName("tableFilePath")]
    public string? TableFilePath { get; set; }
}

public sealed class SheetFieldTemplateDocument
{
    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("fields")]
    public List<SheetFieldTemplateItem> Fields { get; set; } = new();
}

public sealed class SheetFieldTemplateItem
{
    [JsonPropertyName("fieldId")]
    public string FieldId { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("writingGuide")]
    public string WritingGuide { get; set; } = string.Empty;

    [JsonPropertyName("questionHint")]
    public string QuestionHint { get; set; } = string.Empty;

    [JsonPropertyName("defaultDocHint")]
    public string DefaultDocHint { get; set; } = string.Empty;

    [JsonPropertyName("excludeFromStickyPin")]
    public bool ExcludeFromStickyPin { get; set; }

    [JsonPropertyName("requireActivatedFieldTag")]
    public bool RequireActivatedFieldTag { get; set; }

    [JsonPropertyName("triggerAnyTags")]
    public List<string> TriggerAnyTags { get; set; } = new();
}

public sealed class MasterIssueTemplateDocument
{
    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("playbooks")]
    public List<IssuePlaybookTemplate> Playbooks { get; set; } = new();
}

public sealed class IssuePlaybookTemplate
{
    [JsonPropertyName("issuePatternId")]
    public string IssuePatternId { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("governingFieldId")]
    public string? GoverningFieldId { get; set; }

    [JsonPropertyName("suppressProvisoQuestion")]
    public bool SuppressProvisoQuestion { get; set; }

    [JsonPropertyName("contestedIssueSummary")]
    public string ContestedIssueSummary { get; set; } = string.Empty;

    [JsonPropertyName("documentCheckPoints")]
    public List<string> DocumentCheckPoints { get; set; } = new();
}

public sealed class NormalizationRulesDocument
{
    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("scoring")]
    public ScoringRules Scoring { get; set; } = new();

    [JsonPropertyName("singleCharKoreanParticles")]
    public List<string> SingleCharKoreanParticles { get; set; } = new();

    [JsonPropertyName("slotFocusRules")]
    public SlotFocusRulesConfig? SlotFocusRules { get; set; }
}

public sealed class SlotFocusRulesConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("mutuallyExclusiveAxisGroups")]
    public List<List<string>> MutuallyExclusiveAxisGroups { get; set; } = new();

    [JsonPropertyName("specialistCoverageExclusionGates")]
    public List<SpecialistExclusionGateConfig> SpecialistCoverageExclusionGates { get; set; } = new();
}

public sealed class SpecialistExclusionGateConfig
{
    [JsonPropertyName("matchInCoverageItem")]
    public string MatchInCoverageItem { get; set; } = string.Empty;

    [JsonPropertyName("requireAnyTags")]
    public List<string> RequireAnyTags { get; set; } = new();
}

public sealed class FactCollectionSchemaDocument
{
    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("requiredFacts")]
    public List<FactRequirementItem> RequiredFacts { get; set; } = new();

    [JsonPropertyName("fastTrackExclusions")]
    public List<FastTrackExclusionRule> FastTrackExclusions { get; set; } = new();
}

public sealed class FactRequirementItem
{
    [JsonPropertyName("factKey")]
    public string FactKey { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("guide")]
    public string Guide { get; set; } = string.Empty;

    [JsonPropertyName("questionHint")]
    public string QuestionHint { get; set; } = string.Empty;
}

public sealed class FastTrackExclusionRule
{
    [JsonPropertyName("ruleId")]
    public string RuleId { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("triggerTags")]
    public List<string> TriggerTags { get; set; } = new();

    [JsonPropertyName("skipRemainingFacts")]
    public bool SkipRemainingFacts { get; set; } = true;

    [JsonPropertyName("forceImmediateBriefing")]
    public bool ForceImmediateBriefing { get; set; } = true;
}

public sealed class TagRoutingExamplesDocument
{
    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("examples")]
    public List<TagRoutingExampleItem> Examples { get; set; } = new();
}

public sealed class TagRoutingExampleItem
{
    [JsonPropertyName("utterance")]
    public string Utterance { get; set; } = string.Empty;

    [JsonPropertyName("selectedTagIds")]
    public List<string> SelectedTagIds { get; set; } = new();

    [JsonPropertyName("note")]
    public string? Note { get; set; }
}

public sealed class ScoringRules
{
    [JsonPropertyName("layer1Weight")]
    public int Layer1Weight { get; set; } = 6;

    [JsonPropertyName("layer2Weight")]
    public int Layer2Weight { get; set; } = 4;

    [JsonPropertyName("layer3Weight")]
    public int Layer3Weight { get; set; } = 16;

    [JsonPropertyName("lexicalMatchBoost")]
    public int LexicalMatchBoost { get; set; } = 3;

    [JsonPropertyName("minActivationScore")]
    public int MinActivationScore { get; set; } = 6;

    [JsonPropertyName("capLayer1WhenLayer3Unmatched")]
    public bool CapLayer1WhenLayer3Unmatched { get; set; } = true;

    [JsonPropertyName("defaultMaxActiveClauses")]
    public int DefaultMaxActiveClauses { get; set; } = 8;

    [JsonPropertyName("defaultMaxActiveClausesCharBudget")]
    public int DefaultMaxActiveClausesCharBudget { get; set; } = 0;

    [JsonPropertyName("unmatchedLayer3ExclusionPenalty")]
    public int UnmatchedLayer3ExclusionPenalty { get; set; } = 0;

    [JsonPropertyName("notApplicableFieldPenalty")]
    public int NotApplicableFieldPenalty { get; set; } = 0;

    [JsonPropertyName("directTermInClauseBoost")]
    public int DirectTermInClauseBoost { get; set; } = 0;

    [JsonPropertyName("sampleKeywordsPerMenuItem")]
    public int SampleKeywordsPerMenuItem { get; set; } = 8;
}

// =========================================================================
// 2. 계약별 정규화 패키지 모델 (data/policies/<insurer>/<product>/)
// =========================================================================

public sealed class ProductManifestDocument
{
    [JsonPropertyName("contractGroupId")]
    public string ContractGroupId { get; set; } = string.Empty;

    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("aliases")]
    public List<string> Aliases { get; set; } = new();

    /// <summary>향후 확장을 위한 상품 레벨 선택적 태그 목록 (JSON 미기재 시 빈 리스트)</summary>
    [JsonPropertyName("productTags")]
    public List<string> ProductTags { get; set; } = new();

    /// <summary>향후 확장을 위한 일반 보험군/카테고리 키워드 목록 (JSON 미기재 시 빈 리스트)</summary>
    [JsonPropertyName("categoryKeywords")]
    public List<string> CategoryKeywords { get; set; } = new();

    [JsonPropertyName("scopes")]
    public List<PolicyScopeDefinition> Scopes { get; set; } = new();

    [JsonPropertyName("versions")]
    public List<PolicyVersionEntry> Versions { get; set; } = new();
}

public sealed class PolicyScopeDefinition
{
    [JsonPropertyName("scopeId")]
    public string ScopeId { get; set; } = string.Empty;

    [JsonPropertyName("scopeType")]
    public string ScopeType { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("isMandatory")]
    public bool IsMandatory { get; set; }

    [JsonPropertyName("prerequisites")]
    public List<ScopePrerequisiteRule> Prerequisites { get; set; } = new();
}

public sealed class ScopePrerequisiteRule
{
    [JsonPropertyName("fieldId")]
    public string FieldId { get; set; } = string.Empty;

    [JsonPropertyName("suppressWhenFieldNotApplicable")]
    public bool SuppressWhenFieldNotApplicable { get; set; }

    [JsonPropertyName("suppressWhenFilledContainsAny")]
    public List<string> SuppressWhenFilledContainsAny { get; set; } = new();

    [JsonPropertyName("negatedPhrasesToStrip")]
    public List<string> NegatedPhrasesToStrip { get; set; } = new();

    [JsonPropertyName("keepActiveWhenFilledContainsAny")]
    public List<string> KeepActiveWhenFilledContainsAny { get; set; } = new();

    [JsonPropertyName("requireAnyTagWhenFieldFilled")]
    public List<string> RequireAnyTagWhenFieldFilled { get; set; } = new();

    [JsonPropertyName("tagAxisPriority")]
    public bool TagAxisPriority { get; set; }

    [JsonPropertyName("reopenWhenDirectTagIn")]
    public List<string> ReopenWhenDirectTagIn { get; set; } = new();
}

public sealed class PolicyVersionEntry
{
    [JsonPropertyName("versionId")]
    public string VersionId { get; set; } = string.Empty;

    [JsonPropertyName("effectiveFrom")]
    public string EffectiveFrom { get; set; } = string.Empty;

    [JsonPropertyName("effectiveTo")]
    public string? EffectiveTo { get; set; }

    [JsonPropertyName("previousVersionId")]
    public string? PreviousVersionId { get; set; }

    [JsonPropertyName("baseVersionId")]
    public string? BaseVersionId { get; set; }

    [JsonPropertyName("generationLabel")]
    public string? GenerationLabel { get; set; }

    [JsonPropertyName("scopeIds")]
    public List<string> ScopeIds { get; set; } = new();
}

/// <summary>
/// 세대 내 Anchor Base 버전 대비 변경된 조항만 보관하는 Flat Delta 문서 (delta_clauses.json).
/// </summary>
public sealed class ClauseDeltaDocument
{
    [JsonPropertyName("versionId")]
    public string VersionId { get; set; } = string.Empty;

    [JsonPropertyName("baseVersionId")]
    public string BaseVersionId { get; set; } = string.Empty;

    [JsonPropertyName("addedClauses")]
    public List<NormalizedClause> AddedClauses { get; set; } = new();

    [JsonPropertyName("modifiedClauses")]
    public List<NormalizedClause> ModifiedClauses { get; set; } = new();

    [JsonPropertyName("removedClauseIds")]
    public List<string> RemovedClauseIds { get; set; } = new();
}

public sealed class ContractActiveMenuDocument
{
    [JsonPropertyName("contractGroupId")]
    public string ContractGroupId { get; set; } = string.Empty;

    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("compiledAt")]
    public string CompiledAt { get; set; } = string.Empty;

    [JsonPropertyName("compiledFromVersionIds")]
    public List<string> CompiledFromVersionIds { get; set; } = new();

    [JsonPropertyName("totalMasterTagCount")]
    public int TotalMasterTagCount { get; set; }

    [JsonPropertyName("totalActiveTagCount")]
    public int TotalActiveTagCount { get; set; }

    [JsonPropertyName("prunedMasterTagCount")]
    public int PrunedMasterTagCount { get; set; }

    [JsonPropertyName("prunedTagIds")]
    public List<string> PrunedTagIds { get; set; } = new();

    [JsonPropertyName("singleCharKoreanParticles")]
    public List<string> SingleCharKoreanParticles { get; set; } = new();

    [JsonPropertyName("menuItems")]
    public List<ActiveMenuItem> MenuItems { get; set; } = new();
}

public sealed class ActiveMenuItem
{
    [JsonPropertyName("tagId")]
    public string TagId { get; set; } = string.Empty;

    [JsonPropertyName("layer")]
    public int Layer { get; set; }

    [JsonPropertyName("implies")]
    public List<string> Implies { get; set; } = new();

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("sampleKeywordsForAi")]
    public List<string> SampleKeywordsForAi { get; set; } = new();

    [JsonPropertyName("matcherTerms")]
    public List<string> MatcherTerms { get; set; } = new();

    [JsonPropertyName("codePatterns")]
    public List<string> CodePatterns { get; set; } = new();
}

public sealed class ClausesDocument
{
    [JsonPropertyName("versionId")]
    public string VersionId { get; set; } = string.Empty;

    [JsonPropertyName("clauses")]
    public List<NormalizedClause> Clauses { get; set; } = new();
}

public sealed class NormalizedClause
{
    [JsonPropertyName("clauseId")]
    public string ClauseId { get; set; } = string.Empty;

    [JsonPropertyName("scopeId")]
    public string ScopeId { get; set; } = string.Empty;

    [JsonPropertyName("coverageItem")]
    public string CoverageItem { get; set; } = string.Empty;

    [JsonPropertyName("clauseRole")]
    public string ClauseRole { get; set; } = string.Empty;

    [JsonPropertyName("articleTitle")]
    public string ArticleTitle { get; set; } = string.Empty;

    [JsonPropertyName("breadcrumb")]
    public string Breadcrumb { get; set; } = string.Empty;

    [JsonPropertyName("parentLeadText")]
    public string? ParentLeadText { get; set; }

    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("sourcePage")]
    public int SourcePage { get; set; }
}

public sealed class PolicyMetadataDocument
{
    [JsonPropertyName("versionId")]
    public string VersionId { get; set; } = string.Empty;

    [JsonPropertyName("clauseBookmarks")]
    public List<ClauseBookmarkGuide> ClauseBookmarks { get; set; } = new();

    [JsonPropertyName("diffFromPrevious")]
    public List<VersionDiffEntry> DiffFromPrevious { get; set; } = new();
}

public sealed class ClauseTagLayers
{
    [JsonPropertyName("layer1")]
    public List<string> Layer1 { get; set; } = new();

    [JsonPropertyName("layer2")]
    public List<string> Layer2 { get; set; } = new();

    [JsonPropertyName("layer3")]
    public List<string> Layer3 { get; set; } = new();
}

public static class ExclusionModes
{
    public const string None = "None";
    public const string ConditionalWithException = "ConditionalWithException";
    public const string StrictShortCircuit = "StrictShortCircuit";
}

public static class ExclusionScopes
{
    public const string None = "None";
    public const string EncounterWide = "EncounterWide";
    public const string ItemSpecific = "ItemSpecific";
}

public sealed class ClauseBookmarkGuide
{
    [JsonPropertyName("clauseId")]
    public string ClauseId { get; set; } = string.Empty;

    [JsonPropertyName("tagLayers")]
    public ClauseTagLayers TagLayers { get; set; } = new();

    [JsonPropertyName("requiredFieldIds")]
    public List<string> RequiredFieldIds { get; set; } = new();

    /// <summary>None | ConditionalWithException | StrictShortCircuit</summary>
    [JsonPropertyName("exclusionMode")]
    public string ExclusionMode { get; set; } = ExclusionModes.None;

    /// <summary>None | EncounterWide | ItemSpecific (JSON 누락 시 하위호환 기본값 처리)</summary>
    [JsonPropertyName("exclusionScope")]
    public string? ExclusionScope { get; set; }

    [JsonIgnore]
    public string EffectiveExclusionScope
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ExclusionScope))
            {
                return ExclusionScope;
            }

            return string.Equals(ExclusionMode, ExclusionModes.None, StringComparison.OrdinalIgnoreCase)
                ? ExclusionScopes.None
                : ExclusionScopes.EncounterWide;
        }
    }

    [JsonPropertyName("extractedKcdCodes")]
    public List<string> ExtractedKcdCodes { get; set; } = new();

    [JsonPropertyName("isAlwaysOn")]
    public bool IsAlwaysOn { get; set; }

    [JsonPropertyName("linkedClauseIds")]
    public List<string> LinkedClauseIds { get; set; } = new();

    [JsonPropertyName("issuePatternIds")]
    public List<string> IssuePatternIds { get; set; } = new();

    [JsonPropertyName("statuteRefIds")]
    public List<string> StatuteRefIds { get; set; } = new();

    [JsonPropertyName("clauseSpecificNote")]
    public string? ClauseSpecificNote { get; set; }
}

public sealed class VersionDiffEntry
{
    [JsonPropertyName("diffId")]
    public string DiffId { get; set; } = string.Empty;

    [JsonPropertyName("changedClauseIds")]
    public List<string> ChangedClauseIds { get; set; } = new();

    [JsonPropertyName("affectedTags")]
    public List<string> AffectedTags { get; set; } = new();

    [JsonPropertyName("boundaryDate")]
    public string BoundaryDate { get; set; } = string.Empty;

    [JsonPropertyName("previousVersionId")]
    public string PreviousVersionId { get; set; } = string.Empty;

    [JsonPropertyName("summary")]
    public string Summary { get; set; } = string.Empty;
}

public sealed class ExternalReferencesDocument
{
    [JsonPropertyName("versionId")]
    public string VersionId { get; set; } = string.Empty;

    [JsonPropertyName("totalDistinctLaws")]
    public int TotalDistinctLaws { get; set; }

    [JsonPropertyName("totalCitationEntries")]
    public int TotalCitationEntries { get; set; }

    [JsonPropertyName("lawSummary")]
    public List<LawAggregateSummary> LawSummary { get; set; } = new();

    [JsonPropertyName("statuteReferences")]
    public List<StatuteReferenceEntry> StatuteReferences { get; set; } = new();
}

public sealed class LawAggregateSummary
{
    [JsonPropertyName("lawTitle")]
    public string LawTitle { get; set; } = string.Empty;

    [JsonPropertyName("lawCategory")]
    public string LawCategory { get; set; } = string.Empty;

    [JsonPropertyName("allCitedProvisions")]
    public List<string> AllCitedProvisions { get; set; } = new();

    [JsonPropertyName("citingClauseCount")]
    public int CitingClauseCount { get; set; }
}

public sealed class StatuteReferenceEntry
{
    [JsonPropertyName("statuteRefId")]
    public string StatuteRefId { get; set; } = string.Empty;

    [JsonPropertyName("lawTitle")]
    public string LawTitle { get; set; } = string.Empty;

    [JsonPropertyName("lawCategory")]
    public string LawCategory { get; set; } = string.Empty;

    [JsonPropertyName("provisions")]
    public List<string> Provisions { get; set; } = new();

    [JsonPropertyName("rawCitations")]
    public List<string> RawCitations { get; set; } = new();

    [JsonPropertyName("citedByClauseIds")]
    public List<string> CitedByClauseIds { get; set; } = new();
}

// =========================================================================
// 3. 로딩된 메모리 통합 계약 패키지 및 버전 개정 인덱스
// =========================================================================

public sealed class PolicyVersionPackage
{
    public required PolicyVersionEntry VersionInfo { get; init; }
    public required ClausesDocument ClausesDocument { get; init; }
    public required PolicyMetadataDocument MetadataDocument { get; init; }
    public ExternalReferencesDocument? ExternalReferences { get; init; }
    public required IReadOnlyDictionary<string, NormalizedClause> ClausesById { get; init; }
    public required IReadOnlyDictionary<string, ClauseBookmarkGuide> BookmarksById { get; init; }
}

public sealed class VersionDiffIndex
{
    public IReadOnlyList<VersionDiffEntry> AllDiffs { get; init; } = Array.Empty<VersionDiffEntry>();
    public IReadOnlyDictionary<string, IReadOnlyList<VersionDiffEntry>> DiffsByTag { get; init; } =
        new Dictionary<string, IReadOnlyList<VersionDiffEntry>>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, IReadOnlyList<VersionDiffEntry>> DiffsByClauseId { get; init; } =
        new Dictionary<string, IReadOnlyList<VersionDiffEntry>>(StringComparer.Ordinal);
}

public sealed class ContractPolicyPackage
{
    private readonly object _versionMenuLock = new();
    private readonly Dictionary<string, ContractActiveMenuDocument> _versionMenuCache = new(StringComparer.Ordinal);

    public required string ContractGroupId { get; init; }
    public required string DomainId { get; init; }
    public required string PackageDirectory { get; init; }
    public required ProductManifestDocument Manifest { get; init; }
    public required ContractActiveMenuDocument ActiveMenu { get; init; }
    public required IReadOnlyDictionary<string, PolicyScopeDefinition> ScopesById { get; init; }
    public required IReadOnlyDictionary<string, PolicyVersionPackage> VersionsById { get; init; }
    public required VersionDiffIndex VersionDiffIndex { get; init; }

    /// <summary>
    /// 지정 버전에서 유효한 스코프 목록을 반환합니다.
    /// 버전 엔트리에 scopeIds가 명시되어 있으면 해당 목록만 필터링하며, 비어 있으면(하위 호환) 전체 Scopes를 반환합니다.
    /// </summary>
    public IReadOnlyList<PolicyScopeDefinition> GetActiveScopesForVersion(string? versionId)
    {
        if (!string.IsNullOrWhiteSpace(versionId) &&
            VersionsById.TryGetValue(versionId.Trim(), out var ver) &&
            ver.VersionInfo.ScopeIds is { Count: > 0 })
        {
            var allowed = new HashSet<string>(ver.VersionInfo.ScopeIds, StringComparer.Ordinal);
            return Manifest.Scopes.Where(s => allowed.Contains(s.ScopeId)).ToList();
        }

        return Manifest.Scopes;
    }

    public IReadOnlySet<string> GetActiveScopeIdsForVersion(string? versionId)
    {
        return GetActiveScopesForVersion(versionId)
            .Select(s => s.ScopeId)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// 버전이 확정(Resolved)된 경우 해당 버전의 metadata.json에 실제 존재하는 태그(+ implies 상위 태그)만 남긴
    /// 버전 전용 ActiveMenu 뷰를 반환합니다. 미확정(Unresolved/Ambiguous)이거나 단일 버전이면 공용 ActiveMenu를 그대로 반환합니다.
    /// </summary>
    public ContractActiveMenuDocument GetActiveMenuForVersion(
        string? versionId,
        VersionResolutionState versionResolutionState = VersionResolutionState.Resolved)
    {
        if (VersionsById.Count <= 1 ||
            versionResolutionState != VersionResolutionState.Resolved ||
            string.IsNullOrWhiteSpace(versionId))
        {
            return ActiveMenu;
        }

        var key = versionId.Trim();
        if (!VersionsById.TryGetValue(key, out var versionPkg))
        {
            return ActiveMenu;
        }

        lock (_versionMenuLock)
        {
            if (_versionMenuCache.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var usedTags = new HashSet<string>(StringComparer.Ordinal);
            foreach (var bm in versionPkg.MetadataDocument.ClauseBookmarks)
            {
                foreach (var t in bm.TagLayers.Layer1) usedTags.Add(t);
                foreach (var t in bm.TagLayers.Layer2) usedTags.Add(t);
                foreach (var t in bm.TagLayers.Layer3) usedTags.Add(t);
            }

            // 사용된 태그가 함의(implies)하는 상위 태그까지 연쇄 포함
            var menuById = ActiveMenu.MenuItems.ToDictionary(m => m.TagId, StringComparer.Ordinal);
            var queue = new Queue<string>(usedTags);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (!menuById.TryGetValue(current, out var item))
                {
                    continue;
                }

                foreach (var imp in item.Implies)
                {
                    if (usedTags.Add(imp))
                    {
                        queue.Enqueue(imp);
                    }
                }
            }

            var filteredItems = ActiveMenu.MenuItems
                .Where(m => usedTags.Contains(m.TagId))
                .Select(m => new ActiveMenuItem
                {
                    TagId = m.TagId,
                    Layer = m.Layer,
                    Implies = m.Implies.Where(usedTags.Contains).ToList(),
                    Description = m.Description,
                    SampleKeywordsForAi = m.SampleKeywordsForAi.ToList(),
                    MatcherTerms = m.MatcherTerms.ToList(),
                    CodePatterns = m.CodePatterns.ToList()
                })
                .ToList();

            var filteredMenu = new ContractActiveMenuDocument
            {
                ContractGroupId = ActiveMenu.ContractGroupId,
                DomainId = ActiveMenu.DomainId,
                CompiledAt = ActiveMenu.CompiledAt,
                CompiledFromVersionIds = new List<string> { key },
                TotalMasterTagCount = ActiveMenu.TotalMasterTagCount,
                TotalActiveTagCount = filteredItems.Count,
                PrunedMasterTagCount = ActiveMenu.TotalMasterTagCount - filteredItems.Count,
                PrunedTagIds = ActiveMenu.PrunedTagIds
                    .Concat(ActiveMenu.MenuItems.Where(m => !usedTags.Contains(m.TagId)).Select(m => m.TagId))
                    .Distinct(StringComparer.Ordinal)
                    .ToList(),
                SingleCharKoreanParticles = ActiveMenu.SingleCharKoreanParticles.ToList(),
                MenuItems = filteredItems
            };

            _versionMenuCache[key] = filteredMenu;
            return filteredMenu;
        }
    }
}
