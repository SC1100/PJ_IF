using System.Text.Json.Serialization;

namespace InterFacer.Core.Models;

// =========================================================================
// Stage 0 (ContextGathering) JSON 출력 DTO
// =========================================================================

public sealed class Stage0ContextResponseDto
{
    [JsonPropertyName("detectedGoalSummary")]
    public string? DetectedGoalSummary { get; set; }

    [JsonPropertyName("situationSummary")]
    public string? SituationSummary { get; set; }

    [JsonPropertyName("mentionedProductName")]
    public string? MentionedProductName { get; set; }

    [JsonPropertyName("confirmedContractGroupId")]
    public string? ConfirmedContractGroupId { get; set; }

    [JsonPropertyName("mentionedSubscriptionDate")]
    public string? MentionedSubscriptionDate { get; set; }

    [JsonPropertyName("isSubscriptionDateUnknown")]
    public bool IsSubscriptionDateUnknown { get; set; }

    [JsonPropertyName("responseMessage")]
    public string ResponseMessage { get; set; } = string.Empty;
}

// =========================================================================
// Stage 1 (Analyzer) JSON 출력 DTO
// =========================================================================

public sealed class Stage1AnalyzerResponseDto
{
    [JsonPropertyName("detectedGoalSummary")]
    public string? DetectedGoalSummary { get; set; }

    [JsonPropertyName("situationSummary")]
    public string? SituationSummary { get; set; }

    [JsonPropertyName("selectedTagIds")]
    public List<string> SelectedTagIds { get; set; } = new();

    [JsonPropertyName("detectedContractClues")]
    public Stage1ContractCluesDto? DetectedContractClues { get; set; }

    [JsonPropertyName("fieldUpdates")]
    public List<Stage1FieldUpdateDto> FieldUpdates { get; set; } = new();
}

// =========================================================================
// Phase 1 (FactCollection — 원문 로딩 전 기초 상담 팩트 수집) JSON 출력 DTO
// =========================================================================

public sealed class Stage1FactCollectionResponseDto
{
    [JsonPropertyName("detectedGoalSummary")]
    public string? DetectedGoalSummary { get; set; }

    [JsonPropertyName("situationSummary")]
    public string? SituationSummary { get; set; }

    [JsonPropertyName("causeAndCondition")]
    public string? CauseAndCondition { get; set; }

    [JsonPropertyName("causeAxis")]
    public string? CauseAxis { get; set; }

    [JsonPropertyName("visitType")]
    public string? VisitType { get; set; }

    [JsonPropertyName("treatmentsAndCost")]
    public string? TreatmentsAndCost { get; set; }

    [JsonPropertyName("fastTrackExclusionRuleId")]
    public string? FastTrackExclusionRuleId { get; set; }

    [JsonPropertyName("positiveFactTags")]
    public List<string> PositiveFactTags { get; set; } = new();

    [JsonPropertyName("detectedContractClues")]
    public Stage1ContractCluesDto? DetectedContractClues { get; set; }

    [JsonPropertyName("readyForPolicyLookup")]
    public bool ReadyForPolicyLookup { get; set; }

    [JsonPropertyName("responseMessage")]
    public string ResponseMessage { get; set; } = string.Empty;
}

public sealed class Stage1ContractCluesDto
{
    [JsonPropertyName("mentionedProductName")]
    public string? MentionedProductName { get; set; }

    [JsonPropertyName("mentionedSubscriptionDate")]
    public string? MentionedSubscriptionDate { get; set; }

    [JsonPropertyName("isSubscriptionDateUnknown")]
    public bool IsSubscriptionDateUnknown { get; set; }

    [JsonPropertyName("riderUpdates")]
    public List<Stage1RiderUpdateDto>? RiderUpdates { get; set; }
}

public sealed class Stage1RiderUpdateDto
{
    [JsonPropertyName("scopeId")]
    public string ScopeId { get; set; } = string.Empty;

    [JsonPropertyName("state")]
    public string State { get; set; } = string.Empty;
}

public sealed class Stage1FieldUpdateDto
{
    [JsonPropertyName("fieldId")]
    public string FieldId { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("recordedContent")]
    public string? RecordedContent { get; set; }

    [JsonPropertyName("conflictingContent")]
    public string? ConflictingContent { get; set; }
}

// =========================================================================
// Stage 2 (Sheet Writer & Reasoner) JSON 출력 DTO
// =========================================================================

public static class Stage2NextActions
{
    public const string AskQuestion = "AskQuestion";
    public const string ReadyForBriefing = "ReadyForBriefing";
    public const string FinalBriefing = "FinalBriefing";
}

public sealed class Stage2ReasonerResponseDto
{
    [JsonPropertyName("newFieldUpdates")]
    public List<Stage2FieldUpdateDto> NewFieldUpdates { get; set; } = new();

    [JsonPropertyName("excludesEntireGoal")]
    public bool? ExcludesEntireGoal { get; set; }

    [JsonPropertyName("nextAction")]
    public string NextAction { get; set; } = Stage2NextActions.AskQuestion;

    [JsonPropertyName("citedClauseIds")]
    public List<string> CitedClauseIds { get; set; } = new();

    [JsonPropertyName("requestedClauseIds")]
    public List<string> RequestedClauseIds { get; set; } = new();

    [JsonPropertyName("responseMessage")]
    public string ResponseMessage { get; set; } = string.Empty;
}

public sealed class Stage2FieldUpdateDto
{
    [JsonPropertyName("fieldId")]
    public string FieldId { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("recordedContent")]
    public string? RecordedContent { get; set; }

    [JsonPropertyName("triggersExclusion")]
    public bool? TriggersExclusion { get; set; }

    [JsonPropertyName("triggeredExclusionClauseIds")]
    public List<string>? TriggeredExclusionClauseIds { get; set; }
}

// =========================================================================
// ResponseGuardrail 결과 DTO
// =========================================================================

public sealed record GuardrailRenderResult
{
    public required string DisplayMessage { get; init; }
    public required string StoredMessage { get; init; }
    public required IReadOnlyList<string> ValidatedCitedClauseIds { get; init; }
    public required IReadOnlyList<string> DroppedHallucinatedClauseIds { get; init; }
}
