using System.Text.Json.Serialization;

namespace InterFacer.Core.Models;

public enum SessionPhase
{
    Opening = 0,
    ContextGathering = 1,
    FactCollection = 2,
    ActiveExploration = 3,
    FinalBriefing = 4
}

public enum VersionResolutionState
{
    Unresolved = 0,
    Resolved = 1,
    Ambiguous = 2,
    OutOfCatalogRange = 3
}

public enum RiderSubscriptionState
{
    Unasked = 0,
    Subscribed = 1,
    NotSubscribed = 2,
    Unknown = 3
}

public enum SheetFieldStatus
{
    Pending = 0,
    Filled = 1,
    NotApplicable = 2,
    Conflict = 3,
    Unknown = 4
}

public sealed class ConsultationSheet
{
    [JsonPropertyName("sessionId")]
    public string SessionId { get; set; } = string.Empty;

    [JsonPropertyName("state")]
    public SessionPhase State { get; set; } = SessionPhase.Opening;

    [JsonPropertyName("createdAt")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    [JsonPropertyName("updatedAt")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    [JsonPropertyName("userGoal")]
    public string UserGoal { get; set; } = string.Empty;

    [JsonPropertyName("situationSummary")]
    public string SituationSummary { get; set; } = string.Empty;

    [JsonPropertyName("contractContext")]
    public ContractContext ContractContext { get; set; } = new();

    [JsonPropertyName("collectedFacts")]
    public CollectedFactSheet CollectedFacts { get; set; } = new();

    [JsonPropertyName("activatedTags")]
    public List<string> ActivatedTags { get; set; } = new();

    [JsonPropertyName("confirmedMatchedTerms")]
    public List<string> ConfirmedMatchedTerms { get; set; } = new();

    [JsonPropertyName("requestedClauseIds")]
    public List<string> RequestedClauseIds { get; set; } = new();

    [JsonPropertyName("activatedClauseIds")]
    public List<string> ActivatedClauseIds { get; set; } = new();

    [JsonPropertyName("shortCircuitExcluded")]
    public bool ShortCircuitExcluded { get; set; }

    [JsonPropertyName("shortCircuitBlockedByProviso")]
    public bool ShortCircuitBlockedByProviso { get; set; }

    /// <summary>
    /// 이용자의 이번 상담 청구 목적(userGoal) 전체가 단일 면책 사유로 100% 덮여
    /// 별도로 살아남는 다른 청구 내역이 없음을 나타내는 결격 범위 시그널.
    /// </summary>
    [JsonPropertyName("excludesEntireGoal")]
    public bool ExcludesEntireGoal { get; set; }

    [JsonPropertyName("fields")]
    public List<SheetField> Fields { get; set; } = new();

    [JsonPropertyName("detectedIssues")]
    public List<DetectedIssue> DetectedIssues { get; set; } = new();

    [JsonPropertyName("messages")]
    public List<TurnMessage> Messages { get; set; } = new();

    public static ConsultationSheet CreateNew(string? sessionId = null)
    {
        var now = DateTimeOffset.Now;
        return new ConsultationSheet
        {
            SessionId = string.IsNullOrWhiteSpace(sessionId)
                ? $"sess_{now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}"
                : sessionId,
            State = SessionPhase.Opening,
            CreatedAt = now,
            UpdatedAt = now
        };
    }
}

public sealed class ContractContext
{
    [JsonPropertyName("sourceType")]
    public string SourceType { get; set; } = "StandardPolicyDb";

    [JsonPropertyName("contractGroupId")]
    public string? ContractGroupId { get; set; }

    [JsonPropertyName("versionResolutionState")]
    public VersionResolutionState VersionResolutionState { get; set; } = VersionResolutionState.Unresolved;

    [JsonPropertyName("activeBaseVersionId")]
    public string? ActiveBaseVersionId { get; set; }

    [JsonPropertyName("candidateVersionIds")]
    public List<string> CandidateVersionIds { get; set; } = new();

    [JsonPropertyName("confirmedSubscriptionDate")]
    public string? ConfirmedSubscriptionDate { get; set; }

    [JsonPropertyName("unregisteredSubscriptionDateText")]
    public string? UnregisteredSubscriptionDateText { get; set; }

    [JsonPropertyName("versionQuestionAskedCount")]
    public int VersionQuestionAskedCount { get; set; }

    [JsonPropertyName("riderStates")]
    public Dictionary<string, RiderSubscriptionState> RiderStates { get; set; } =
        new(StringComparer.Ordinal);

    [JsonPropertyName("lastAskedRiderScopeIds")]
    public List<string> LastAskedRiderScopeIds { get; set; } = new();
}

public sealed class CollectedFactSheet
{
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

    [JsonPropertyName("subscriptionDateAsked")]
    public bool SubscriptionDateAsked { get; set; }

    [JsonPropertyName("isComplete")]
    public bool IsComplete { get; set; }

    [JsonIgnore]
    public bool HasAnyData =>
        !string.IsNullOrWhiteSpace(CauseAndCondition) ||
        !string.IsNullOrWhiteSpace(CauseAxis) ||
        !string.IsNullOrWhiteSpace(VisitType) ||
        !string.IsNullOrWhiteSpace(TreatmentsAndCost) ||
        !string.IsNullOrWhiteSpace(FastTrackExclusionRuleId) ||
        PositiveFactTags.Count > 0;
}

public sealed class SheetField
{
    [JsonPropertyName("fieldId")]
    public string FieldId { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("sourceClauseIds")]
    public List<string> SourceClauseIds { get; set; } = new();

    [JsonPropertyName("status")]
    public SheetFieldStatus Status { get; set; } = SheetFieldStatus.Pending;

    [JsonPropertyName("recordedContent")]
    public string? RecordedContent { get; set; }

    [JsonPropertyName("conflictingContent")]
    public string? ConflictingContent { get; set; }

    /// <summary>해당 항목에서 면책 사유가 확인되었음을 나타내는 부분/항목 단위 면책 마커</summary>
    [JsonPropertyName("triggersExclusion")]
    public bool TriggersExclusion { get; set; }

    /// <summary>해당 항목의 면책 판단에 관여된 구체 면책 ClauseId 추적 목록</summary>
    [JsonPropertyName("triggeredExclusionClauseIds")]
    public List<string> TriggeredExclusionClauseIds { get; set; } = new();

    [JsonPropertyName("documentCheckHint")]
    public string? DocumentCheckHint { get; set; }
}

public sealed class DetectedIssue
{
    [JsonPropertyName("issueId")]
    public string IssueId { get; set; } = string.Empty;

    [JsonPropertyName("sourceClauseId")]
    public string SourceClauseId { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("summary")]
    public string Summary { get; set; } = string.Empty;

    [JsonPropertyName("documentCheckPoints")]
    public List<string> DocumentCheckPoints { get; set; } = new();
}

public sealed class TurnMessage
{
    [JsonPropertyName("turn")]
    public int Turn { get; set; }

    [JsonPropertyName("role")]
    public string Role { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;

    [JsonPropertyName("citedClauseIds")]
    public List<string>? CitedClauseIds { get; set; }

    [JsonPropertyName("timestamp")]
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
}

public sealed record SessionSummary(
    string SessionId,
    SessionPhase State,
    string UserGoal,
    string? ContractGroupId,
    DateTimeOffset UpdatedAt,
    int MessageCount);
