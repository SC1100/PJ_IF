using InterFacer.Core.Models;
using InterFacer.Core.Options;

namespace InterFacer.Core.Engine;

/// <summary>
/// 상담 시트 규칙 평가기 (Q2 + Q5 확정 규격 준수).
/// 1) Stage 1/2 시트 업데이트 안전 반영 (Conflict 시 기존 recordedContent 절대 보존, Filled 보충 갱신 수용, Unknown 즉시 패스)
/// 2) 무질문 경계 쟁점 포착 (활성 조항 issuePatternIds -> master_issue_template.json -> detectedIssues 자동 마킹)
/// 3) 3대 안전 조건 기반 결격 단락 평가 (① Conflict 부재 ② exclusionMode 단서 보호 ③ exclusionScope + ExcludesEntireGoal 복합 청구 보호)
/// 4) 행동 우선순위 기반 TurnDirective 산출: ResolveConflict -> ShortCircuit FinalBriefing -> AskQuestion(Version/Rider/Pending) -> FinalBriefing
/// </summary>
public sealed class SheetRuleEvaluator
{
    public TurnDirective Evaluate(
        ConsultationSheet sheet,
        IReadOnlyList<ActiveClauseContext> activeClauses,
        VersionAndRiderScanResult scanResult,
        DomainMasterTemplates templates,
        EngineSettings engineSettings,
        SheetEvaluationInput? evaluationInput = null,
        bool checkUnverifiedProvisoPreGuard = false)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(activeClauses);
        ArgumentNullException.ThrowIfNull(scanResult);
        ArgumentNullException.ThrowIfNull(templates);
        ArgumentNullException.ThrowIfNull(engineSettings);

        // 1) 시트 필드 업데이트 안전 반영 (Q5.1)
        ApplyFieldUpdates(sheet, evaluationInput);

        // 2) 무질문 경계 쟁점 포착 (Silent Issue Flagging)
        var newlyDetectedIssueIds = FlagSilentIssues(sheet, activeClauses, templates);

        var conflictFieldIds = sheet.Fields
            .Where(f => f.Status == SheetFieldStatus.Conflict)
            .Select(f => f.FieldId)
            .ToList();

        var pendingFieldIds = sheet.Fields
            .Where(f => f.Status == SheetFieldStatus.Pending)
            .Select(f => f.FieldId)
            .ToList();

        // 3) 단서 보호 + exclusionScope + 복합 청구 보호 기반 결격 단락 평가 (Q2.3)
        var (shortCircuitExcluded, shortCircuitBlockedByProviso, shortCircuitReason, shortCircuitClauseIds) =
            EvaluateShortCircuit(sheet, activeClauses, conflictFieldIds, pendingFieldIds, engineSettings);

        sheet.ShortCircuitExcluded = shortCircuitExcluded;
        sheet.ShortCircuitBlockedByProviso = shortCircuitBlockedByProviso;

        // Pass 1 보호: Stage 1이 TriggersExclusion=true만 마킹하고 아직 Stage 2가 원문 대조로 TriggeredExclusionClauseIds를
        // 특정하기 전인데 활성 ConditionalWithException 조항이 연결되어 있다면, 직행 FinalBriefing을 막고 Stage 2(AskQuestion)에서 단서를 검토하도록 유지
        var hasUnverifiedProvisoExclusion = checkUnverifiedProvisoPreGuard &&
                                            HasUnverifiedConditionalExclusion(sheet, activeClauses, templates);

        // 4) Q5.2 확정 우선순위에 따라 TurnActionMode 결정
        //    (단, 활성 조항 또는 조립된 시트 항목이 0개면 아직 상황 사실 파악 전이므로 절대 FinalBriefing으로 진입 금지)
        TurnActionMode actionMode;
        if (conflictFieldIds.Count > 0)
        {
            actionMode = TurnActionMode.ResolveConflict;
        }
        else if (shortCircuitExcluded)
        {
            actionMode = TurnActionMode.FinalBriefing;
        }
        else if (activeClauses.Count == 0 ||
                 sheet.Fields.Count == 0 ||
                 scanResult.RequireVersionResolution ||
                 scanResult.RequireRiderResolution ||
                 pendingFieldIds.Count > 0 ||
                 hasUnverifiedProvisoExclusion)
        {
            actionMode = TurnActionMode.AskQuestion;
        }
        else
        {
            actionMode = TurnActionMode.FinalBriefing;
        }

        // 결격 단락 평가 확정 시 불필요한 Unknown 확인 요청 자체를 생략(헛수고 방지)
        var decisiveUnknownFieldIds = shortCircuitExcluded
            ? new List<string>()
            : sheet.Fields
                .Where(f => f.Status == SheetFieldStatus.Unknown)
                .Select(f => f.FieldId)
                .ToList();

        return new TurnDirective
        {
            ActionMode = actionMode,
            RequireVersionResolution = scanResult.RequireVersionResolution,
            PendingBoundaryDates = scanResult.PendingBoundaryDates,
            MatchedDiffs = scanResult.MatchedDiffs,
            RequireRiderResolution = scanResult.RequireRiderResolution,
            PendingRiderScopeIds = scanResult.PendingRiderScopeIds,
            ConflictFieldIds = conflictFieldIds,
            PendingFieldIds = pendingFieldIds,
            DecisiveUnknownFieldIds = decisiveUnknownFieldIds,
            ShortCircuitExcluded = shortCircuitExcluded,
            ShortCircuitBlockedByProviso = shortCircuitBlockedByProviso,
            ShortCircuitReason = shortCircuitReason,
            ShortCircuitClauseIds = shortCircuitClauseIds,
            NewlyDetectedIssueIds = newlyDetectedIssueIds,
            ActiveClauses = activeClauses
        };
    }

    public static void ApplyFieldUpdates(ConsultationSheet sheet, SheetEvaluationInput? evaluationInput)
    {
        if (evaluationInput is null)
        {
            return;
        }

        if (evaluationInput.ExcludesEntireGoal.HasValue)
        {
            sheet.ExcludesEntireGoal = evaluationInput.ExcludesEntireGoal.Value;
        }

        if (evaluationInput.FieldUpdates.Count == 0)
        {
            return;
        }

        var fieldsById = sheet.Fields.ToDictionary(f => f.FieldId, StringComparer.Ordinal);

        foreach (var update in evaluationInput.FieldUpdates)
        {
            if (!fieldsById.TryGetValue(update.FieldId, out var field))
            {
                continue;
            }

            switch (update.Status)
            {
                case SheetFieldStatus.Conflict:
                    // 기존 Filled 내용을 절대 덮어쓰지 않고 보존 + conflictingContent만 병기
                    field.Status = SheetFieldStatus.Conflict;
                    if (string.IsNullOrWhiteSpace(field.RecordedContent) &&
                        !string.IsNullOrWhiteSpace(update.RecordedContent))
                    {
                        field.RecordedContent = update.RecordedContent.Trim();
                    }

                    var conflictText = !string.IsNullOrWhiteSpace(update.ConflictingContent)
                        ? update.ConflictingContent.Trim()
                        : update.RecordedContent?.Trim();
                    if (!string.IsNullOrWhiteSpace(conflictText))
                    {
                        field.ConflictingContent = conflictText;
                    }

                    break;

                case SheetFieldStatus.Filled:
                    // 자연스러운 사실 보충 갱신 수용 + 이전 Conflict 해소 시 conflictingContent 초기화
                    field.Status = SheetFieldStatus.Filled;
                    if (!string.IsNullOrWhiteSpace(update.RecordedContent))
                    {
                        field.RecordedContent = update.RecordedContent.Trim();
                    }

                    field.ConflictingContent = null;
                    break;

                case SheetFieldStatus.Unknown:
                    // 대화 중 재질문 없이 즉시 Unknown 확정 패스
                    field.Status = SheetFieldStatus.Unknown;
                    if (!string.IsNullOrWhiteSpace(update.RecordedContent))
                    {
                        field.RecordedContent = update.RecordedContent.Trim();
                    }

                    field.ConflictingContent = null;
                    break;

                case SheetFieldStatus.NotApplicable:
                    field.Status = SheetFieldStatus.NotApplicable;
                    if (!string.IsNullOrWhiteSpace(update.RecordedContent))
                    {
                        field.RecordedContent = update.RecordedContent.Trim();
                    }

                    field.ConflictingContent = null;
                    field.TriggersExclusion = false;
                    field.TriggeredExclusionClauseIds.Clear();
                    break;

                case SheetFieldStatus.Pending:
                    field.Status = SheetFieldStatus.Pending;
                    break;
            }

            if (update.Status != SheetFieldStatus.NotApplicable)
            {
                if (update.TriggersExclusion.HasValue)
                {
                    field.TriggersExclusion = update.TriggersExclusion.Value;
                }

                if (update.TriggeredExclusionClauseIds is { Count: > 0 })
                {
                    foreach (var cid in update.TriggeredExclusionClauseIds)
                    {
                        if (!string.IsNullOrWhiteSpace(cid) &&
                            !field.TriggeredExclusionClauseIds.Contains(cid, StringComparer.Ordinal))
                        {
                            field.TriggeredExclusionClauseIds.Add(cid);
                        }
                    }
                }
            }
        }
    }

    private static List<string> FlagSilentIssues(
        ConsultationSheet sheet,
        IReadOnlyList<ActiveClauseContext> activeClauses,
        DomainMasterTemplates templates)
    {
        var activeById = activeClauses.ToDictionary(c => c.Clause.ClauseId, StringComparer.Ordinal);
        var fieldsById = sheet.Fields.ToDictionary(f => f.FieldId, StringComparer.Ordinal);

        bool IsClauseTopicClosedAsNotApplicable(ClauseBookmarkGuide bookmark)
        {
            if (bookmark.RequiredFieldIds.Count == 0 || fieldsById.Count == 0)
            {
                return false;
            }

            var mappedFields = bookmark.RequiredFieldIds
                .Where(fieldsById.ContainsKey)
                .Select(id => fieldsById[id])
                .ToList();

            return mappedFields.Count > 0 &&
                   mappedFields.All(f => f.Status == SheetFieldStatus.NotApplicable);
        }

        bool IsPlaybookSuppressedByGoverningField(string issuePatternId)
        {
            if (!templates.IssuePlaybooksById.TryGetValue(issuePatternId, out var pb) ||
                string.IsNullOrWhiteSpace(pb.GoverningFieldId))
            {
                return false;
            }

            return fieldsById.TryGetValue(pb.GoverningFieldId, out var govField) &&
                   govField.Status == SheetFieldStatus.NotApplicable;
        }

        // 전제조건 배제로 비활성화되었거나 지배 시트 항목(governingFieldId) / 연결 항목 전체가 NotApplicable로 닫힌 무관 쟁점 정리
        // (추후 이용자가 번복하여 조항·필드가 다시 활성화되면 아래 루프에서 즉시 재부착됨)
        sheet.DetectedIssues.RemoveAll(existing =>
            !activeById.TryGetValue(existing.SourceClauseId, out var activeCtx) ||
            IsClauseTopicClosedAsNotApplicable(activeCtx.Bookmark) ||
            IsPlaybookSuppressedByGoverningField(existing.IssueId));

        var existingIssueIds = sheet.DetectedIssues
            .Select(i => i.IssueId)
            .ToHashSet(StringComparer.Ordinal);
        var newlyAdded = new List<string>();

        foreach (var activeClause in activeClauses)
        {
            if (IsClauseTopicClosedAsNotApplicable(activeClause.Bookmark))
            {
                continue;
            }

            foreach (var issuePatternId in activeClause.Bookmark.IssuePatternIds)
            {
                if (existingIssueIds.Contains(issuePatternId) ||
                    IsPlaybookSuppressedByGoverningField(issuePatternId))
                {
                    continue;
                }

                if (!templates.IssuePlaybooksById.TryGetValue(issuePatternId, out var playbook))
                {
                    continue;
                }

                sheet.DetectedIssues.Add(new DetectedIssue
                {
                    IssueId = playbook.IssuePatternId,
                    SourceClauseId = activeClause.Clause.ClauseId,
                    Title = playbook.Title,
                    Summary = playbook.ContestedIssueSummary,
                    DocumentCheckPoints = new List<string>(playbook.DocumentCheckPoints)
                });

                existingIssueIds.Add(issuePatternId);
                newlyAdded.Add(issuePatternId);
            }
        }

        return newlyAdded;
    }

    private static (bool Excluded, bool BlockedByProviso, string? Reason, List<string> ClauseIds) EvaluateShortCircuit(
        ConsultationSheet sheet,
        IReadOnlyList<ActiveClauseContext> activeClauses,
        IReadOnlyList<string> conflictFieldIds,
        IReadOnlyList<string> pendingFieldIds,
        EngineSettings engineSettings)
    {
        var matchedShortCircuitClauseIds = new List<string>();

        if (!engineSettings.EnableShortCircuitExclusion)
        {
            return (false, false, null, matchedShortCircuitClauseIds);
        }

        // 조건 ①: Conflict 항목이 있으면 사실 확인이 우선하므로 단락 평가 보류
        if (conflictFieldIds.Count > 0)
        {
            return (false, false, null, matchedShortCircuitClauseIds);
        }

        var filledExclusionFields = sheet.Fields
            .Where(f => f.Status == SheetFieldStatus.Filled && f.TriggersExclusion)
            .ToList();

        if (filledExclusionFields.Count == 0)
        {
            return (false, false, null, matchedShortCircuitClauseIds);
        }

        var activeById = activeClauses.ToDictionary(c => c.Clause.ClauseId, StringComparer.Ordinal);
        var blockedByProviso = false;

        foreach (var field in filledExclusionFields)
        {
            // 항목에 명시된 TriggeredExclusionClauseIds 우선, 미지정 시 SourceClauseIds 중 활성 면책 조항 참조
            var candidateIds = field.TriggeredExclusionClauseIds.Count > 0
                ? field.TriggeredExclusionClauseIds
                : field.SourceClauseIds;

            var involvedExclusions = candidateIds
                .Where(activeById.ContainsKey)
                .Select(id => activeById[id])
                .Where(c => !string.Equals(c.Bookmark.ExclusionMode, ExclusionModes.None, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (involvedExclusions.Count == 0)
            {
                continue;
            }

            // 조건 ②: ConditionalWithException 단서 보유 조항 보호 가드
            var hasConditionalWithException = involvedExclusions.Any(c =>
                string.Equals(c.Bookmark.ExclusionMode, ExclusionModes.ConditionalWithException, StringComparison.OrdinalIgnoreCase));

            if (hasConditionalWithException)
            {
                if (pendingFieldIds.Count > 0)
                {
                    blockedByProviso = true;
                }

                // 단서 포함 조항은 StrictShortCircuit이 아니므로 조기 단락 발동 금지
                continue;
            }

            // 조건 ③: StrictShortCircuit + exclusionScope(EncounterWide / ItemSpecific) & ExcludesEntireGoal 가드
            var strictExclusions = involvedExclusions
                .Where(c => string.Equals(c.Bookmark.ExclusionMode, ExclusionModes.StrictShortCircuit, StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var strictClause in strictExclusions)
            {
                var scope = strictClause.Bookmark.EffectiveExclusionScope;

                if (string.Equals(scope, ExclusionScopes.EncounterWide, StringComparison.OrdinalIgnoreCase))
                {
                    if (sheet.ExcludesEntireGoal)
                    {
                        if (!matchedShortCircuitClauseIds.Contains(strictClause.Clause.ClauseId, StringComparer.Ordinal))
                        {
                            matchedShortCircuitClauseIds.Add(strictClause.Clause.ClauseId);
                        }
                    }
                }
                else if (string.Equals(scope, ExclusionScopes.ItemSpecific, StringComparison.OrdinalIgnoreCase))
                {
                    // ItemSpecific은 청구 목적 자체가 해당 특정 비용 단독(ExcludesEntireGoal == true)일 때만 단락 허용
                    if (sheet.ExcludesEntireGoal)
                    {
                        if (!matchedShortCircuitClauseIds.Contains(strictClause.Clause.ClauseId, StringComparer.Ordinal))
                        {
                            matchedShortCircuitClauseIds.Add(strictClause.Clause.ClauseId);
                        }
                    }
                }
            }
        }

        if (matchedShortCircuitClauseIds.Count > 0 && !blockedByProviso)
        {
            var scopesSummary = matchedShortCircuitClauseIds
                .Select(id => activeById[id].Bookmark.EffectiveExclusionScope)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var reason = $"StrictShortCircuit 확정 (Scope: {string.Join("/", scopesSummary)}, Clauses: {string.Join(", ", matchedShortCircuitClauseIds)})";
            return (true, false, reason, matchedShortCircuitClauseIds);
        }

        return (false, blockedByProviso, null, matchedShortCircuitClauseIds);
    }

    private static bool HasUnverifiedConditionalExclusion(
        ConsultationSheet sheet,
        IReadOnlyList<ActiveClauseContext> activeClauses,
        DomainMasterTemplates? templates)
    {
        if (sheet.Fields.Count == 0 || activeClauses.Count == 0)
        {
            return false;
        }

        var existingProvisoClauseIds = sheet.Fields
            .Where(f => SheetComposer.IsProvisoFieldId(f.FieldId))
            .Select(f => f.FieldId[SheetComposer.ProvisoFieldPrefix.Length..])
            .ToHashSet(StringComparer.Ordinal);

        var activeById = activeClauses.ToDictionary(c => c.Clause.ClauseId, StringComparer.Ordinal);

        foreach (var field in sheet.Fields)
        {
            if (field.Status != SheetFieldStatus.Filled ||
                !field.TriggersExclusion ||
                SheetComposer.IsProvisoFieldId(field.FieldId))
            {
                continue;
            }

            // Stage 1 사전 기입 단계에서 TriggeredExclusionClauseIds가 아직 비어 있는 경우:
            // SourceClauseIds 중 아직 proviso:: 항목이 열리지 않은 ConditionalWithException 활성 조항이 있으면 Stage 2 검토 강제
            // (단, Silent Flagging 쟁점으로 질문이 억제된 조항은 제외)
            if (field.TriggeredExclusionClauseIds.Count == 0)
            {
                var hasActiveProvisoSource = field.SourceClauseIds.Any(cid =>
                    !existingProvisoClauseIds.Contains(cid) &&
                    activeById.TryGetValue(cid, out var ac) &&
                    string.Equals(ac.Bookmark.ExclusionMode, ExclusionModes.ConditionalWithException, StringComparison.OrdinalIgnoreCase) &&
                    !SheetComposer.IsProvisoSuppressedBySilentIssue(ac, templates));

                if (hasActiveProvisoSource)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
