using System.Text.Json.Serialization;

namespace InterFacer.Normalizer.Models;

public sealed class NormalizedPolicyPackage
{
    public required string InsurerId { get; init; }
    public required string ProductId { get; init; }
    public required ProductManifestDocument Manifest { get; init; }
    public required ContractActiveMenuDocument ActiveMenu { get; init; }
    public required ClausesDocument Clauses { get; init; }
    public ClauseDeltaDocument? ClauseDelta { get; init; }
    public ClausesDocument? AnchorClauses { get; init; }
    public required PolicyMetadataDocument Metadata { get; init; }
    public required ExternalReferencesDocument ExternalReferences { get; init; }
    public required LexiconCandidatesDocument LexiconCandidates { get; init; }
    public StatuteCandidatesDocument StatuteCandidates { get; init; } = new();
    public required int FilteredNonNormativeBlockCount { get; init; }
}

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

    [JsonPropertyName("scopes")]
    public List<PolicyScopeDefinition> Scopes { get; set; } = new();

    [JsonPropertyName("versions")]
    public List<PolicyVersionEntry> Versions { get; set; } = new();

    [JsonPropertyName("customTagExtensions")]
    public List<TagDefinition> CustomTagExtensions { get; set; } = new();
}

/// <summary>
/// [계약 하위 레벨 전용 태그 메뉴판: active_menu.json]
/// 도메인 공통 템플릿으로부터 해당 계약 원문에 실제 사용된 태그·단일명사·코드만 발췌 컴파일한 산출물.
/// 런타임 Stage 1의 닫힌 집합 태그 선택지 및 C# 0-토큰 선매칭 사전으로 작동한다.
/// </summary>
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
/// 체이닝(A->B->C) 없이 항상 단일 Anchor(A)를 직접 참조한다.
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

/// <summary>
/// 약관 원문 스트링을 켜는 순수 책갈피 및 조항 단일 매핑 포인터 모델.
/// </summary>
public sealed class ClauseBookmarkGuide
{
    [JsonPropertyName("clauseId")]
    public string ClauseId { get; set; } = string.Empty;

    [JsonPropertyName("tagLayers")]
    public ClauseTagLayers TagLayers { get; set; } = new();

    /// <summary>
    /// 이 조항이 ON 될 때 C# SheetComposer가 최소 상담 시트에 조립할 표준 항목 ID 단일 매핑 (sheet_field_template.json 참조)
    /// </summary>
    [JsonPropertyName("requiredFieldIds")]
    public List<string> RequiredFieldIds { get; set; } = new();

    /// <summary>
    /// None | ConditionalWithException | StrictShortCircuit
    /// </summary>
    [JsonPropertyName("exclusionMode")]
    public string ExclusionMode { get; set; } = "None";

    /// <summary>
    /// None | EncounterWide | ItemSpecific
    /// </summary>
    [JsonPropertyName("exclusionScope")]
    public string ExclusionScope { get; set; } = "None";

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
