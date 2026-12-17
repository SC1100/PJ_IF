namespace InterFacer.Core.Models;

public enum ContractMatchConfidence
{
    None = 0,
    Candidates = 1,
    ExactMatch = 2
}

public enum ContractMatchSource
{
    DisplayName = 0,
    Alias = 1,
    ProductTag = 2,
    CategoryKeyword = 3
}

public sealed record ContractMatchCandidate(
    string ContractGroupId,
    string DisplayName,
    string MatchedTerm,
    ContractMatchSource MatchSource);

public sealed record ContractMatchResult(
    ContractMatchConfidence Confidence,
    ContractPolicyPackage? ExactContract,
    IReadOnlyList<ContractMatchCandidate> Candidates);

public enum TurnActionMode
{
    AskQuestion = 0,
    ResolveConflict = 1,
    FinalBriefing = 2
}

public sealed record ActiveClauseContext
{
    public required NormalizedClause Clause { get; init; }
    public required ClauseBookmarkGuide Bookmark { get; init; }
    public int ActivationScore { get; init; }
    public bool HasNoUnmatchedLayer3 { get; init; }
    public bool IsStickyPinned { get; init; }
    public bool IsLinked { get; init; }
    public bool IsAlwaysOn { get; init; }
    public int LogicalOrderRank { get; init; }
}

public sealed record ClauseActivationResult
{
    public IReadOnlyList<string> DirectTags { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ImpliedAddedTags { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> CumulativeTags { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ActiveClauseContext> ActiveClauses { get; init; } = Array.Empty<ActiveClauseContext>();
    public IReadOnlyList<string> ExcludedByNotSubscribedClauseIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> AutoClosedPendingFieldIds { get; init; } = Array.Empty<string>();
}

public sealed record SheetComposeResult
{
    public IReadOnlyList<string> NewlyAddedFieldIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> TotalRequiredFieldIds { get; init; } = Array.Empty<string>();
}

public sealed record VersionAndRiderScanResult
{
    public bool RequireVersionResolution { get; init; }
    public IReadOnlyList<string> PendingBoundaryDates { get; init; } = Array.Empty<string>();
    public IReadOnlyList<VersionDiffEntry> MatchedDiffs { get; init; } = Array.Empty<VersionDiffEntry>();
    public bool RequireRiderResolution { get; init; }
    public IReadOnlyList<string> PendingRiderScopeIds { get; init; } = Array.Empty<string>();
}

public sealed record SheetFieldUpdateInput
{
    public required string FieldId { get; init; }
    public SheetFieldStatus Status { get; init; }
    public string? RecordedContent { get; init; }
    public string? ConflictingContent { get; init; }
    public bool? TriggersExclusion { get; init; }
    public IReadOnlyList<string>? TriggeredExclusionClauseIds { get; init; }
}

public sealed record SheetEvaluationInput
{
    public IReadOnlyList<SheetFieldUpdateInput> FieldUpdates { get; init; } = Array.Empty<SheetFieldUpdateInput>();
    public bool? ExcludesEntireGoal { get; init; }
}

public sealed record TurnDirective
{
    public TurnActionMode ActionMode { get; init; }
    public bool RequireVersionResolution { get; init; }
    public IReadOnlyList<string> PendingBoundaryDates { get; init; } = Array.Empty<string>();
    public IReadOnlyList<VersionDiffEntry> MatchedDiffs { get; init; } = Array.Empty<VersionDiffEntry>();
    public bool RequireRiderResolution { get; init; }
    public IReadOnlyList<string> PendingRiderScopeIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ConflictFieldIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> PendingFieldIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> DecisiveUnknownFieldIds { get; init; } = Array.Empty<string>();
    public bool ShortCircuitExcluded { get; init; }
    public bool ShortCircuitBlockedByProviso { get; init; }
    public string? ShortCircuitReason { get; init; }
    public IReadOnlyList<string> ShortCircuitClauseIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> NewlyDetectedIssueIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ActiveClauseContext> ActiveClauses { get; init; } = Array.Empty<ActiveClauseContext>();
    public string? VersionSwitchNotice { get; init; }
}
