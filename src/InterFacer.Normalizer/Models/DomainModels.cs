using System.Text.Json.Serialization;

namespace InterFacer.Normalizer.Models;

/// <summary>
/// 도메인 공통 템플릿 묶음 (data/templates/{domainId}/).
/// 계약 원문 정규화 시 기준 틀로 사용되며, 실제 상담 실행(런타임) 시에도 업로드된 상태로 함께 참조된다.
/// </summary>
public sealed class MasterTemplatePack
{
    public required MasterTagTemplateDocument TagTemplate { get; init; }
    public required MasterLexiconTemplateDocument LexiconTemplate { get; init; }
    public required SheetFieldTemplateDocument SheetFieldTemplate { get; init; }
    public required MasterIssueTemplateDocument IssueTemplate { get; init; }
}

public sealed class MasterTagTemplateDocument
{
    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("layers")]
    public List<TagLayerInfo> Layers { get; set; } = new();

    [JsonPropertyName("tags")]
    public List<TagDefinition> Tags { get; set; } = new();
}

public sealed class TagLayerInfo
{
    [JsonPropertyName("layer")]
    public int Layer { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class TagDefinition
{
    [JsonPropertyName("tagId")]
    public string TagId { get; set; } = string.Empty;

    [JsonPropertyName("layer")]
    public int Layer { get; set; } = 1;

    [JsonPropertyName("implies")]
    public List<string> Implies { get; set; } = new();

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;
}

public sealed class MasterLexiconTemplateDocument
{
    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("entries")]
    public List<MasterLexiconEntry> Entries { get; set; } = new();
}

public sealed class MasterLexiconEntry
{
    [JsonPropertyName("tagId")]
    public string TagId { get; set; } = string.Empty;

    [JsonPropertyName("policySignals")]
    public List<string> PolicySignals { get; set; } = new();

    [JsonPropertyName("everydayTerms")]
    public List<string> EverydayTerms { get; set; } = new();

    [JsonPropertyName("codePatterns")]
    public List<string> CodePatterns { get; set; } = new();
}

/// <summary>
/// 정규화된 개별 상담 시트 항목 템플릿 (data/templates/{domainId}/sheet_field_template.json).
/// 정규화 시 조항별 requiredFieldIds 단일 매핑을 생성하고, 런타임에 C# SheetComposer가 참조해 최소 상담 시트를 조립한다.
/// </summary>
public sealed class SheetFieldTemplateDocument
{
    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("fields")]
    public List<SheetFieldTemplateEntry> Fields { get; set; } = new();
}

public sealed class SheetFieldTemplateEntry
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

    [JsonPropertyName("triggerClauseRoles")]
    public List<string> TriggerClauseRoles { get; set; } = new();

    [JsonPropertyName("triggerAnyTags")]
    public List<string> TriggerAnyTags { get; set; } = new();

    [JsonPropertyName("triggerTextKeywords")]
    public List<string> TriggerTextKeywords { get; set; } = new();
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
    public List<IssuePlaybookEntry> Playbooks { get; set; } = new();
}

public sealed class IssuePlaybookEntry
{
    [JsonPropertyName("issuePatternId")]
    public string IssuePatternId { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("triggerAnyTags")]
    public List<string> TriggerAnyTags { get; set; } = new();

    [JsonPropertyName("triggerTextKeywords")]
    public List<string> TriggerTextKeywords { get; set; } = new();

    [JsonPropertyName("triggerClauseRoles")]
    public List<string> TriggerClauseRoles { get; set; } = new();

    [JsonPropertyName("contestedIssueSummary")]
    public string ContestedIssueSummary { get; set; } = string.Empty;

    [JsonPropertyName("documentCheckPoints")]
    public List<string> DocumentCheckPoints { get; set; } = new();
}

public sealed class LexiconCandidatesDocument
{
    [JsonPropertyName("domainId")]
    public string DomainId { get; set; } = string.Empty;

    [JsonPropertyName("generatedAt")]
    public string GeneratedAt { get; set; } = string.Empty;

    [JsonPropertyName("sourceContractGroupId")]
    public string SourceContractGroupId { get; set; } = string.Empty;

    [JsonPropertyName("sourceVersionId")]
    public string SourceVersionId { get; set; } = string.Empty;

    [JsonPropertyName("candidates")]
    public List<LexiconCandidateItem> Candidates { get; set; } = new();
}

public sealed class LexiconCandidateItem
{
    [JsonPropertyName("policyTerm")]
    public string PolicyTerm { get; set; } = string.Empty;

    [JsonPropertyName("purifiedOrEverydayTerm")]
    public string PurifiedOrEverydayTerm { get; set; } = string.Empty;

    [JsonPropertyName("sourcePage")]
    public int SourcePage { get; set; }

    [JsonPropertyName("reviewStatus")]
    public string ReviewStatus { get; set; } = "PendingTemplateMerge";
}
