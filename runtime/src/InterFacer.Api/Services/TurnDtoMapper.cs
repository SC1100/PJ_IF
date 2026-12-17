using InterFacer.Api.Contracts;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Engine;
using InterFacer.Core.Models;
using InterFacer.Core.Options;

namespace InterFacer.Api.Services;

/// <summary>
/// InterFacer.Core의 ConsultationSheet / PolicyRepository 모델을
/// 프론트엔드 전용 구조화 DTO로 무변형 투영한다. (CLI 문자열 파싱 금지)
/// </summary>
public sealed class TurnDtoMapper
{
    private readonly IPolicyRepository _policyRepository;
    private readonly IPromptProvider _promptProvider;
    private readonly InterFacerSettings _settings;

    public TurnDtoMapper(
        IPolicyRepository policyRepository,
        IPromptProvider promptProvider,
        InterFacerSettings settings)
    {
        _policyRepository = policyRepository;
        _promptProvider = promptProvider;
        _settings = settings;
    }

    public ContractSummaryDto MapContractSummary(ContractPolicyPackage contract)
    {
        var versions = contract.Manifest.Versions
            .OrderByDescending(v => v.EffectiveFrom, StringComparer.Ordinal)
            .Select(v => new ContractVersionDto(
                v.VersionId,
                v.GenerationLabel,
                v.EffectiveFrom,
                v.EffectiveTo,
                v.ScopeIds.ToList()))
            .ToList();

        var scopes = contract.Manifest.Scopes
            .Select(s => new ContractScopeDto(
                s.ScopeId,
                s.ScopeType,
                s.DisplayName,
                s.IsMandatory))
            .ToList();

        return new ContractSummaryDto(
            contract.ContractGroupId,
            contract.DomainId,
            contract.Manifest.DisplayName,
            contract.Manifest.Aliases.ToList(),
            TurnOrchestrator.FormatSupportedVersionRange(contract),
            versions,
            scopes);
    }

    public SheetSnapshotDto MapSheetSnapshot(ConsultationSheet sheet)
    {
        var contract = ResolveContract(sheet);
        var version = ResolveActiveVersion(sheet, contract);

        var versionInfo = version?.VersionInfo;
        var effectiveRange = versionInfo is null
            ? null
            : $"{versionInfo.EffectiveFrom} ~ {versionInfo.EffectiveTo ?? "현재"}";

        var riders = BuildRiderStatuses(sheet, contract);

        var contractDto = new ContractContextDto(
            sheet.ContractContext.ContractGroupId,
            contract?.Manifest.DisplayName,
            versionInfo?.VersionId ?? sheet.ContractContext.ActiveBaseVersionId,
            versionInfo?.GenerationLabel,
            effectiveRange,
            contract is null ? null : TurnOrchestrator.FormatSupportedVersionRange(contract),
            sheet.ContractContext.VersionResolutionState.ToString(),
            sheet.ContractContext.ConfirmedSubscriptionDate,
            sheet.ContractContext.UnregisteredSubscriptionDateText,
            riders);

        var facts = sheet.CollectedFacts;
        var factsDto = new CollectedFactsDto(
            facts.CauseAndCondition,
            facts.CauseAxis,
            facts.VisitType,
            facts.TreatmentsAndCost,
            facts.FastTrackExclusionRuleId,
            facts.IsComplete);

        var fields = sheet.Fields
            .Select(f => new SheetFieldDto(
                f.FieldId,
                f.Title,
                f.Status.ToString(),
                f.RecordedContent,
                f.ConflictingContent,
                f.TriggersExclusion,
                f.TriggeredExclusionClauseIds.ToList(),
                f.FieldId.StartsWith("proviso::", StringComparison.OrdinalIgnoreCase),
                f.DocumentCheckHint))
            .ToList();

        var issues = sheet.DetectedIssues
            .Select(i => new DetectedIssueDto(
                i.IssueId,
                i.SourceClauseId,
                i.Title,
                i.Summary,
                i.DocumentCheckPoints.ToList()))
            .ToList();

        return new SheetSnapshotDto(
            sheet.SessionId,
            sheet.State.ToString(),
            sheet.UserGoal,
            sheet.SituationSummary,
            sheet.ShortCircuitExcluded,
            sheet.ShortCircuitBlockedByProviso,
            sheet.ExcludesEntireGoal,
            contractDto,
            factsDto,
            sheet.ActivatedTags.ToList(),
            sheet.ActivatedClauseIds.Count,
            fields,
            issues);
    }

    public TurnResultDto MapTurnResult(ConsultationSheet sheet, ChatTurnResponse turnResponse)
    {
        var lastAssistant = sheet.Messages
            .LastOrDefault(m => string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase));

        var turnNumber = lastAssistant?.Turn
            ?? (sheet.Messages.Count > 0 ? sheet.Messages.Max(m => m.Turn) : 1);

        var responseKind = ResolveCurrentResponseKind(sheet);
        var isFinalBriefing = string.Equals(responseKind, "FinalBriefing", StringComparison.Ordinal);

        var contract = ResolveContract(sheet);
        var version = ResolveActiveVersion(sheet, contract);
        var citedIds = lastAssistant?.CitedClauseIds ?? new List<string>();

        var citedClauses = MapCitedClauses(citedIds, version);
        var versionDiffCaveat = isFinalBriefing
            ? BuildVersionDiffCaveat(sheet, citedIds, contract, version)
            : null;
        var disclaimer = isFinalBriefing ? LoadDisclaimerOrNull() : null;

        var bodyMarkdown = !string.IsNullOrWhiteSpace(lastAssistant?.Content)
            ? lastAssistant.Content
            : turnResponse.AssistantMessage;

        return new TurnResultDto(
            sheet.SessionId,
            turnNumber,
            sheet.State.ToString(),
            responseKind,
            bodyMarkdown,
            citedClauses,
            versionDiffCaveat,
            disclaimer,
            MapSheetSnapshot(sheet),
            new TurnMetricsDto(
                turnResponse.ElapsedMs,
                turnResponse.PromptTokens,
                turnResponse.CompletionTokens));
    }

    public SessionDetailDto MapSessionDetail(ConsultationSheet sheet, string openingMessage)
    {
        var contract = ResolveContract(sheet);
        var version = ResolveActiveVersion(sheet, contract);
        var disclaimer = LoadDisclaimerOrNull();

        var lastAssistantIndex = -1;
        for (var i = sheet.Messages.Count - 1; i >= 0; i--)
        {
            if (string.Equals(sheet.Messages[i].Role, "assistant", StringComparison.OrdinalIgnoreCase))
            {
                lastAssistantIndex = i;
                break;
            }
        }

        var messages = new List<SessionMessageDto>(sheet.Messages.Count);
        for (var i = 0; i < sheet.Messages.Count; i++)
        {
            var msg = sheet.Messages[i];
            var isAssistant = string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase);

            if (!isAssistant)
            {
                messages.Add(new SessionMessageDto(
                    msg.Turn,
                    msg.Role,
                    msg.Content,
                    msg.Timestamp,
                    ResponseKind: null,
                    CitedClauses: Array.Empty<CitedClauseDto>(),
                    VersionDiffCaveat: null,
                    Disclaimer: null));
                continue;
            }

            var citedIds = msg.CitedClauseIds ?? new List<string>();
            var citedClauses = MapCitedClauses(citedIds, version);
            var isLatestAssistant = i == lastAssistantIndex;

            string responseKind;
            if (isLatestAssistant)
            {
                responseKind = ResolveCurrentResponseKind(sheet);
            }
            else if (citedIds.Count > 0)
            {
                responseKind = "FinalBriefing";
            }
            else
            {
                responseKind = "Question";
            }

            var isFinalBriefing = string.Equals(responseKind, "FinalBriefing", StringComparison.Ordinal);
            var versionDiffCaveat = isFinalBriefing
                ? BuildVersionDiffCaveat(sheet, citedIds, contract, version)
                : null;

            messages.Add(new SessionMessageDto(
                msg.Turn,
                msg.Role,
                msg.Content,
                msg.Timestamp,
                responseKind,
                citedClauses,
                versionDiffCaveat,
                isFinalBriefing ? disclaimer : null));
        }

        return new SessionDetailDto(
            sheet.SessionId,
            sheet.State.ToString(),
            sheet.CreatedAt,
            sheet.UpdatedAt,
            openingMessage,
            messages,
            MapSheetSnapshot(sheet));
    }

    public string ResolveCurrentResponseKind(ConsultationSheet sheet)
    {
        if (sheet.ContractContext.VersionResolutionState == VersionResolutionState.OutOfCatalogRange)
        {
            return "OutOfCatalogRange";
        }

        if (sheet.State == SessionPhase.FinalBriefing)
        {
            return "FinalBriefing";
        }

        if (sheet.Fields.Any(f => f.Status == SheetFieldStatus.Conflict))
        {
            return "Conflict";
        }

        if (sheet.State == SessionPhase.ContextGathering)
        {
            return "ContextGathering";
        }

        return "Question";
    }

    private ContractPolicyPackage? ResolveContract(ConsultationSheet sheet)
    {
        var groupId = sheet.ContractContext.ContractGroupId;
        return string.IsNullOrWhiteSpace(groupId)
            ? null
            : _policyRepository.GetContract(groupId);
    }

    private PolicyVersionPackage? ResolveActiveVersion(ConsultationSheet sheet, ContractPolicyPackage? contract)
    {
        if (contract is null)
        {
            return null;
        }

        var versionId = sheet.ContractContext.ActiveBaseVersionId;
        if (!string.IsNullOrWhiteSpace(versionId) &&
            contract.VersionsById.TryGetValue(versionId, out var direct))
        {
            return direct;
        }

        return _policyRepository.ResolveVersion(
            contract.ContractGroupId,
            versionId,
            _settings.Engine.DefaultBaseVersionStrategy);
    }

    private static IReadOnlyList<RiderStatusDto> BuildRiderStatuses(
        ConsultationSheet sheet,
        ContractPolicyPackage? contract)
    {
        if (contract is null)
        {
            return sheet.ContractContext.RiderStates
                .Select(kvp => new RiderStatusDto(kvp.Key, kvp.Key, kvp.Value.ToString()))
                .ToList();
        }

        var activeScopes = contract.GetActiveScopesForVersion(sheet.ContractContext.ActiveBaseVersionId)
            .Where(s => !s.IsMandatory)
            .ToList();

        var results = new List<RiderStatusDto>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var scope in activeScopes)
        {
            var state = sheet.ContractContext.RiderStates.TryGetValue(scope.ScopeId, out var recorded)
                ? recorded.ToString()
                : RiderSubscriptionState.Unasked.ToString();

            results.Add(new RiderStatusDto(scope.ScopeId, scope.DisplayName, state));
            seen.Add(scope.ScopeId);
        }

        foreach (var kvp in sheet.ContractContext.RiderStates)
        {
            if (seen.Add(kvp.Key))
            {
                var displayName = contract.ScopesById.TryGetValue(kvp.Key, out var scopeDef)
                    ? scopeDef.DisplayName
                    : kvp.Key;
                results.Add(new RiderStatusDto(kvp.Key, displayName, kvp.Value.ToString()));
            }
        }

        return results;
    }

    private static IReadOnlyList<CitedClauseDto> MapCitedClauses(
        IReadOnlyList<string> citedClauseIds,
        PolicyVersionPackage? version)
    {
        if (citedClauseIds.Count == 0 || version is null)
        {
            return Array.Empty<CitedClauseDto>();
        }

        var list = new List<CitedClauseDto>(citedClauseIds.Count);
        foreach (var clauseId in citedClauseIds)
        {
            if (!version.ClausesById.TryGetValue(clauseId, out var clause))
            {
                continue;
            }

            list.Add(new CitedClauseDto(
                clause.ClauseId,
                clause.ScopeId,
                clause.ClauseRole,
                clause.ArticleTitle,
                clause.Breadcrumb,
                clause.ParentLeadText,
                clause.Text,
                clause.SourcePage,
                version.VersionInfo.VersionId));
        }

        return list;
    }

    private static VersionDiffCaveatDto? BuildVersionDiffCaveat(
        ConsultationSheet sheet,
        IReadOnlyList<string> citedClauseIds,
        ContractPolicyPackage? contract,
        PolicyVersionPackage? currentVersion)
    {
        if (sheet.ContractContext.VersionResolutionState != VersionResolutionState.Ambiguous ||
            contract is null ||
            currentVersion is null ||
            contract.Manifest.Versions.Count <= 1 ||
            citedClauseIds.Count == 0)
        {
            return null;
        }

        var activatedTagSet = sheet.ActivatedTags.Count > 0
            ? new HashSet<string>(sheet.ActivatedTags, StringComparer.Ordinal)
            : null;

        var comparisons = CrossVersionClauseComparer.FindComparisonsForCitedClauses(
            contract,
            currentVersion,
            citedClauseIds,
            activatedTagSet,
            maxResults: 6);

        if (comparisons.Count == 0)
        {
            return null;
        }

        var boundaryDates = contract.Manifest.Versions
            .Select(v => v.EffectiveFrom)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(d => d, StringComparer.Ordinal)
            .Skip(1)
            .ToList();

        if (boundaryDates.Count == 0 && !string.IsNullOrWhiteSpace(currentVersion.VersionInfo.EffectiveFrom))
        {
            boundaryDates.Add(currentVersion.VersionInfo.EffectiveFrom);
        }

        var currentInfo = currentVersion.VersionInfo;
        var items = comparisons.Select(cmp => new VersionComparisonItemDto(
            cmp.CurrentClause.ClauseId,
            cmp.CurrentClause.ArticleTitle,
            cmp.OtherVersionInfo.VersionId,
            cmp.OtherVersionInfo.GenerationLabel,
            $"{cmp.OtherVersionInfo.EffectiveFrom} ~ {cmp.OtherVersionInfo.EffectiveTo ?? "현재"}",
            cmp.MatchKind,
            cmp.OtherClause.ArticleTitle,
            cmp.OtherClause.ClauseId,
            cmp.OtherClause.Text,
            cmp.OtherClause.SourcePage)).ToList();

        return new VersionDiffCaveatDto(
            boundaryDates,
            currentInfo.VersionId,
            currentInfo.GenerationLabel,
            $"{currentInfo.EffectiveFrom} ~ {currentInfo.EffectiveTo ?? "현재"}",
            items);
    }

    private string? LoadDisclaimerOrNull()
    {
        var path = _settings.Engine.DisclaimerPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var text = _promptProvider.LoadPrompt(path).Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
