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
    public MasterStatuteTemplateDocument StatuteTemplate { get; init; } = new();
    public FactCollectionSchemaDocument? FactCollectionSchema { get; init; }
    public TagRoutingExamplesDocument? TagRoutingExamples { get; init; }
    public string TemplateDirectoryPath { get; init; } = string.Empty;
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

    [JsonPropertyName("excludeFromStickyPin")]
    public bool ExcludeFromStickyPin { get; set; }

    [JsonPropertyName("requireActivatedFieldTag")]
    public bool RequireActivatedFieldTag { get; set; }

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

    [JsonPropertyName("governingFieldId")]
    public string? GoverningFieldId { get; set; }

    [JsonPropertyName("suppressProvisoQuestion")]
    public bool SuppressProvisoQuestion { get; set; }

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


/// <summary>
/// 도메인 공통 법령·시행령·시행규칙·고시 사전 (data/templates/{domainId}/master_statute_template.json).
/// 모든 계약의 metadata.json 내 statuteRefIds 포인터가 공동 참조하며,
/// 수백 개 질환·시술이 나열된 거대 별표는 tableFilePath(statute_tables/*.json)로 외장 분리한다.
/// </summary>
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

/// <summary>
/// 거대 명단형 별표(질환명·KCD·시술 목록 등) 외장 파일 스키마 (data/templates/{domainId}/statute_tables/*.json).
/// </summary>
public sealed class StatuteTableDocument
{
    [JsonPropertyName("statuteRefId")]
    public string StatuteRefId { get; set; } = string.Empty;

    [JsonPropertyName("tableTitle")]
    public string TableTitle { get; set; } = string.Empty;

    [JsonPropertyName("effectiveBasisNote")]
    public string? EffectiveBasisNote { get; set; }

    [JsonPropertyName("items")]
    public List<StatuteTableItem> Items { get; set; } = new();
}

public sealed class StatuteTableItem
{
    [JsonPropertyName("code")]
    public string? Code { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("detailNote")]
    public string? DetailNote { get; set; }
}

/// <summary>
/// 계약 컴파일 시 공통 법령 사전(master_statute_template.json)에 아직 등록되지 않은
/// 신규 인용 법령·시행령·별표 항목만 자동 수집하는 후보 큐 (statute_candidates.json).
/// </summary>
public sealed class StatuteCandidatesDocument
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
    public List<StatuteCandidateItem> Candidates { get; set; } = new();
}

public sealed class StatuteCandidateItem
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

    [JsonPropertyName("reviewStatus")]
    public string ReviewStatus { get; set; } = "PendingStatuteDictionaryEntry";
}

/// <summary>
/// Phase 1(FactCollection) 기초 사실 수집 스키마 및 절대 면책 Fast-Track 규칙 (data/templates/{domainId}/fact_collection_schema.json).
/// </summary>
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

/// <summary>
/// Stage 1 LLM 2단 복합 태깅(1차 후보 힌트 문맥 검수 및 일상 비유 매핑)용 도메인 공통 Few-shot 탐색 예시
/// (data/templates/{domainId}/tag_routing_examples.json).
/// </summary>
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
