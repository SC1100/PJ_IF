using System.Text.Json.Serialization;

namespace InterFacer.Normalizer.Models;

/// <summary>
/// 3-Layer 태그 묶음 (Layer 1: 대분류 진입층 / Layer 2: 구조·조건 분기층 / Layer 3: 세부 특칙층)
/// </summary>
public sealed class ClauseTagLayers
{
    [JsonPropertyName("layer1")]
    public List<string> Layer1 { get; set; } = new();

    [JsonPropertyName("layer2")]
    public List<string> Layer2 { get; set; } = new();

    [JsonPropertyName("layer3")]
    public List<string> Layer3 { get; set; } = new();

    public IEnumerable<string> AllTags() => Layer1.Concat(Layer2).Concat(Layer3);
}

/// <summary>
/// 순수 약관 원문 입력 소스 모델.
/// 수동 태그(curatedTagLayers)·수동 링크·수동 쟁점 필드를 일절 포함하지 않으며,
/// 오직 원문 텍스트와 문서 계층 구조만 보유한다.
/// </summary>
public sealed class RawPolicySourceDocument
{
    [JsonPropertyName("insurerId")]
    public string InsurerId { get; set; } = string.Empty;

    [JsonPropertyName("productId")]
    public string ProductId { get; set; } = string.Empty;

    [JsonPropertyName("contractGroupId")]
    public string ContractGroupId { get; set; } = string.Empty;

    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("aliases")]
    public List<string> Aliases { get; set; } = new();

    [JsonPropertyName("versionId")]
    public string VersionId { get; set; } = string.Empty;

    [JsonPropertyName("effectiveFrom")]
    public string EffectiveFrom { get; set; } = string.Empty;

    [JsonPropertyName("effectiveTo")]
    public string? EffectiveTo { get; set; }

    [JsonPropertyName("previousVersionId")]
    public string? PreviousVersionId { get; set; }

    /// <summary>
    /// Flat Anchor + Delta 참조 기준 버전 ID.
    /// null이면 본인이 세대 Anchor Base(전체 clauses.json 저장), 값이 있으면 해당 Anchor 대비 delta_clauses.json만 저장.
    /// </summary>
    [JsonPropertyName("baseVersionId")]
    public string? BaseVersionId { get; set; }

    /// <summary>세대 구분 레이블 (예: "4세대", "5세대")</summary>
    [JsonPropertyName("generationLabel")]
    public string? GenerationLabel { get; set; }

    /// <summary>세대 교체 등 명시적 개정 경계 요약(선택). 자동 산출 Diff와 병합된다.</summary>
    [JsonPropertyName("versionDiffSummaries")]
    public List<VersionDiffEntry>? VersionDiffSummaries { get; set; }

    [JsonPropertyName("scopes")]
    public List<PolicyScopeDefinition> Scopes { get; set; } = new();

    [JsonPropertyName("purifiedTermPairs")]
    public List<RawPurifiedTermPair> PurifiedTermPairs { get; set; } = new();

    [JsonPropertyName("blocks")]
    public List<RawSourceBlock> Blocks { get; set; } = new();
}

public sealed class RawPurifiedTermPair
{
    [JsonPropertyName("originalTerm")]
    public string OriginalTerm { get; set; } = string.Empty;

    [JsonPropertyName("purifiedTerm")]
    public string PurifiedTerm { get; set; } = string.Empty;

    [JsonPropertyName("sourcePage")]
    public int SourcePage { get; set; }
}

public sealed class RawSourceBlock
{
    [JsonPropertyName("clauseId")]
    public string ClauseId { get; set; } = string.Empty;

    [JsonPropertyName("zone")]
    public string Zone { get; set; } = "NormativeContract";

    [JsonPropertyName("scopeId")]
    public string ScopeId { get; set; } = string.Empty;

    [JsonPropertyName("coverageItem")]
    public string CoverageItem { get; set; } = string.Empty;

    [JsonPropertyName("clauseRole")]
    public string ClauseRole { get; set; } = string.Empty;

    [JsonPropertyName("articleTitle")]
    public string ArticleTitle { get; set; } = string.Empty;

    [JsonPropertyName("hierarchyPath")]
    public List<string> HierarchyPath { get; set; } = new();

    [JsonPropertyName("parentLeadText")]
    public string? ParentLeadText { get; set; }

    [JsonPropertyName("verbatimText")]
    public string VerbatimText { get; set; } = string.Empty;

    [JsonPropertyName("sourcePage")]
    public int SourcePage { get; set; }

    [JsonPropertyName("isAlwaysOn")]
    public bool IsAlwaysOn { get; set; }
}
