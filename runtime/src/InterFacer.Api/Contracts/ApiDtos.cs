namespace InterFacer.Api.Contracts;

public sealed record ApiErrorDto(
    string Code,
    string Message);

public sealed record HealthResponseDto(
    string Status,
    bool LlmConfigured,
    IReadOnlyList<string> LlmConfigIssues,
    string ProviderType,
    string ModelName,
    int ContractCount,
    int TotalVersionCount,
    string StorageProvider,
    DateTimeOffset ServerTimeUtc);

public sealed record ContractSummaryDto(
    string ContractGroupId,
    string DomainId,
    string DisplayName,
    IReadOnlyList<string> Aliases,
    string SupportedRangeText,
    IReadOnlyList<ContractVersionDto> Versions,
    IReadOnlyList<ContractScopeDto> Scopes);

public sealed record ContractVersionDto(
    string VersionId,
    string? GenerationLabel,
    string EffectiveFrom,
    string? EffectiveTo,
    IReadOnlyList<string> ScopeIds);

public sealed record ContractScopeDto(
    string ScopeId,
    string ScopeType,
    string DisplayName,
    bool IsMandatory);

public sealed record CreateSessionResponseDto(
    string SessionId,
    string StateLabel,
    string OpeningMessage,
    DateTimeOffset CreatedAt,
    SheetSnapshotDto SheetSnapshot);

public sealed record SessionListItemDto(
    string SessionId,
    string State,
    string UserGoal,
    string? ContractGroupId,
    string? ContractDisplayName,
    DateTimeOffset UpdatedAt,
    int MessageCount);

public sealed record SessionDetailDto(
    string SessionId,
    string StateLabel,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string OpeningMessage,
    IReadOnlyList<SessionMessageDto> Messages,
    SheetSnapshotDto SheetSnapshot);

public sealed record SessionMessageDto(
    int Turn,
    string Role,
    string Content,
    DateTimeOffset Timestamp,
    string? ResponseKind,
    IReadOnlyList<CitedClauseDto> CitedClauses,
    VersionDiffCaveatDto? VersionDiffCaveat,
    string? Disclaimer);

public sealed record SendTurnRequestDto(
    string Message);

public sealed record TurnResultDto(
    string SessionId,
    int TurnNumber,
    string StateLabel,
    string ResponseKind,
    string BodyMarkdown,
    IReadOnlyList<CitedClauseDto> CitedClauses,
    VersionDiffCaveatDto? VersionDiffCaveat,
    string? Disclaimer,
    SheetSnapshotDto SheetSnapshot,
    TurnMetricsDto Metrics);

public sealed record CitedClauseDto(
    string ClauseId,
    string ScopeId,
    string ClauseRole,
    string ArticleTitle,
    string Breadcrumb,
    string? ParentLeadText,
    string Text,
    int SourcePage,
    string VersionId);

public sealed record VersionDiffCaveatDto(
    IReadOnlyList<string> BoundaryDates,
    string CurrentVersionId,
    string? CurrentGeneration,
    string CurrentEffectiveRange,
    IReadOnlyList<VersionComparisonItemDto> Comparisons);

public sealed record VersionComparisonItemDto(
    string CurrentClauseId,
    string CurrentArticleTitle,
    string OtherVersionId,
    string? OtherGeneration,
    string OtherEffectiveRange,
    string MatchKind,
    string OtherArticleTitle,
    string OtherClauseId,
    string OtherText,
    int OtherSourcePage);

public sealed record SheetSnapshotDto(
    string SessionId,
    string State,
    string UserGoal,
    string SituationSummary,
    bool ShortCircuitExcluded,
    bool ShortCircuitBlockedByProviso,
    bool ExcludesEntireGoal,
    ContractContextDto ContractContext,
    CollectedFactsDto CollectedFacts,
    IReadOnlyList<string> ActivatedTags,
    int ActivatedClauseCount,
    IReadOnlyList<SheetFieldDto> Fields,
    IReadOnlyList<DetectedIssueDto> DetectedIssues);

public sealed record ContractContextDto(
    string? ContractGroupId,
    string? DisplayName,
    string? ActiveBaseVersionId,
    string? GenerationLabel,
    string? EffectiveRange,
    string? SupportedRangeText,
    string VersionResolutionState,
    string? ConfirmedSubscriptionDate,
    string? UnregisteredSubscriptionDateText,
    IReadOnlyList<RiderStatusDto> Riders);

public sealed record RiderStatusDto(
    string ScopeId,
    string DisplayName,
    string State);

public sealed record CollectedFactsDto(
    string? CauseAndCondition,
    string? CauseAxis,
    string? VisitType,
    string? TreatmentsAndCost,
    string? FastTrackExclusionRuleId,
    bool IsComplete);

public sealed record SheetFieldDto(
    string FieldId,
    string Title,
    string Status,
    string? RecordedContent,
    string? ConflictingContent,
    bool TriggersExclusion,
    IReadOnlyList<string> TriggeredExclusionClauseIds,
    bool IsProvisoField,
    string? DocumentCheckHint);

public sealed record DetectedIssueDto(
    string IssueId,
    string SourceClauseId,
    string Title,
    string Summary,
    IReadOnlyList<string> DocumentCheckPoints);

public sealed record TurnMetricsDto(
    long ElapsedMs,
    int? PromptTokens,
    int? CompletionTokens);

public sealed record SseProgressEventDto(
    string Stage,
    long ElapsedMs);
