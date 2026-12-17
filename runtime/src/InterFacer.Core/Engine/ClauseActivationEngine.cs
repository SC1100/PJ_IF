using InterFacer.Core.Models;
using InterFacer.Core.Options;

namespace InterFacer.Core.Engine;

/// <summary>
/// 3-Layer 느슨한 책갈피 점수 기반 조항 활성화 엔진 (Q1 확정 규격 준수).
/// - 배타 속성 강제 소거 배제 (단, NotSubscribed 특약 scopeId는 Sticky/AlwaysOn/Linked보다 최우선 제외)
/// - 세션 누적 태그 기준 점수화 + HasNoUnmatchedLayer3 동점 타이브레이커
/// - NotApplicable 제외 전 유효 시트 항목(Pending/Conflict/Filled/Unknown)의 sourceClauseIds Sticky Pin 보호
/// - Top MaxActiveClauses + AlwaysOn 선정 후 Sticky Pin + linkedClauseIds 합집합 확장
/// - 프롬프트 주입용 논리 순서 정렬: Definition → Coverage → Limit → Exclusion
/// </summary>
public sealed class ClauseActivationEngine
{
    public ClauseActivationResult Activate(
        ContractPolicyPackage contract,
        PolicyVersionPackage version,
        ConsultationSheet sheet,
        ScoringRules scoring,
        EngineSettings engineSettings,
        IEnumerable<string> currentTurnLexicalTags,
        IEnumerable<string> currentTurnSemanticTags,
        DomainMasterTemplates? templates = null,
        IEnumerable<string>? confirmedMatchedTerms = null)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(scoring);
        ArgumentNullException.ThrowIfNull(engineSettings);

        var activeMenu = contract.ActiveMenu;
        var lexicalList = currentTurnLexicalTags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var lexicalSet = new HashSet<string>(lexicalList, StringComparer.Ordinal);

        var (allowedSemanticTags, _) = ActiveMenuWhitelistGuard.FilterAllowedTags(
            currentTurnSemanticTags,
            activeMenu);

        var directTurnTags = lexicalList
            .Concat(allowedSemanticTags)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // 세션 누적 태그(sheet.ActivatedTags ∪ 이번 턴 신규 태그) + implies 확장
        var mergedSeedTags = sheet.ActivatedTags
            .Concat(directTurnTags)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var (cumulativeTags, impliedAddedTags) = KeywordTagMatcher.ExpandImpliedTags(mergedSeedTags, activeMenu);
        var cumulativeSet = new HashSet<string>(cumulativeTags, StringComparer.Ordinal);

        sheet.ActivatedTags = cumulativeTags;

        // 2단 복합 태깅에서 LLM이 문맥 확인 후 채택한 세부 matchedTerm(상위 범용 tagId와 동일한 단어 제외)을 세션에 누적 보존
        var allMenuTagIds = activeMenu.MenuItems
            .Select(m => m.TagId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (confirmedMatchedTerms is not null)
        {
            foreach (var rawTerm in confirmedMatchedTerms)
            {
                var trimmedTerm = rawTerm?.Trim();
                if (!string.IsNullOrWhiteSpace(trimmedTerm) &&
                    trimmedTerm.Length >= 2 &&
                    !allMenuTagIds.Contains(trimmedTerm) &&
                    !sheet.ConfirmedMatchedTerms.Contains(trimmedTerm, StringComparer.OrdinalIgnoreCase))
                {
                    sheet.ConfirmedMatchedTerms.Add(trimmedTerm);
                }
            }
        }

        var activeConfirmedTerms = sheet.ConfirmedMatchedTerms
            .Where(t => !string.IsNullOrWhiteSpace(t) && t.Length >= 2 && !allMenuTagIds.Contains(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var notApplicableFieldIds = sheet.Fields
            .Where(f => f.Status == SheetFieldStatus.NotApplicable && !string.IsNullOrWhiteSpace(f.FieldId))
            .Select(f => f.FieldId)
            .ToHashSet(StringComparer.Ordinal);

        // 1) NotSubscribed 확정 특약 + 전제조건 일시 보류(Suppressed) 특약 scopeId 집합
        //    (단, Suppressed는 RiderStates 원본을 건드리지 않으므로 이용자 번복·추가 시 즉시 복구됨)
        var notSubscribedScopes = sheet.ContractContext.RiderStates
            .Where(kvp => kvp.Value == RiderSubscriptionState.NotSubscribed)
            .Select(kvp => kvp.Key)
            .ToHashSet(StringComparer.Ordinal);

        var directTurnSet = directTurnTags.ToHashSet(StringComparer.Ordinal);
        var suppressedScopeViolations = ScopePrerequisiteEvaluator.GetSuppressedScopeViolatedFieldIds(
            contract,
            sheet,
            directTurnSet);

        // RE-03: 이용자가 명시적으로 가입(Subscribed)한 특약이 전제조건 미충족으로 일시 보류된 경우,
        // 최종 브리핑에서 비해당 근거 원문으로 인용할 수 있도록 위반 전제 항목에 대응하는 Definition 조항만 보존
        var preservedSubscribedDefinitionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (scopeId, violatedFieldIds) in suppressedScopeViolations)
        {
            if (!sheet.ContractContext.RiderStates.TryGetValue(scopeId, out var riderState) ||
                riderState != RiderSubscriptionState.Subscribed ||
                violatedFieldIds.Count == 0)
            {
                continue;
            }

            foreach (var bm in version.MetadataDocument.ClauseBookmarks)
            {
                if (!version.ClausesById.TryGetValue(bm.ClauseId, out var c) ||
                    !string.Equals(c.ScopeId, scopeId, StringComparison.Ordinal) ||
                    !string.Equals(c.ClauseRole, "Definition", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (bm.RequiredFieldIds.Any(violatedFieldIds.Contains))
                {
                    preservedSubscribedDefinitionIds.Add(bm.ClauseId);
                }
            }
        }

        var slotFocus = templates?.NormalizationRules.SlotFocusRules;
        var activeExclusiveAxes = new List<(string ActiveTag, HashSet<string> OpposingTags)>();
        if (slotFocus is { Enabled: true } && slotFocus.MutuallyExclusiveAxisGroups.Count > 0)
        {
            foreach (var group in slotFocus.MutuallyExclusiveAxisGroups)
            {
                if (group is null || group.Count < 2)
                {
                    continue;
                }

                var matchedInGroup = group
                    .Where(t => !string.IsNullOrWhiteSpace(t) && cumulativeSet.Contains(t))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                // 단일 축으로 명확히 잠긴 경우(예: '상해'만 활성이고 '질병'은 비활성)에만 반대 축 조항 배제
                if (matchedInGroup.Count == 1)
                {
                    var activeTag = matchedInGroup[0];
                    var opposing = group
                        .Where(t => !string.IsNullOrWhiteSpace(t) && !string.Equals(t, activeTag, StringComparison.Ordinal))
                        .ToHashSet(StringComparer.Ordinal);
                    if (opposing.Count > 0)
                    {
                        activeExclusiveAxes.Add((activeTag, opposing));
                    }
                }
            }
        }

        var excludedByNotSubscribed = new List<string>();
        bool IsEligibleClause(string clauseId, out NormalizedClause? clause, out ClauseBookmarkGuide? bookmark)
        {
            clause = null;
            bookmark = null;
            if (!version.ClausesById.TryGetValue(clauseId, out clause) ||
                !version.BookmarksById.TryGetValue(clauseId, out bookmark))
            {
                return false;
            }

            if (notSubscribedScopes.Contains(clause.ScopeId))
            {
                if (!excludedByNotSubscribed.Contains(clauseId, StringComparer.Ordinal))
                {
                    excludedByNotSubscribed.Add(clauseId);
                }

                return false;
            }

            if (suppressedScopeViolations.ContainsKey(clause.ScopeId) &&
                !preservedSubscribedDefinitionIds.Contains(clauseId))
            {
                return false;
            }

            if (slotFocus is { Enabled: true } && !bookmark.IsAlwaysOn)
            {
                foreach (var (activeTag, opposingTags) in activeExclusiveAxes)
                {
                    var hasOpposing = bookmark.TagLayers.Layer1.Any(opposingTags.Contains) ||
                                      bookmark.TagLayers.Layer2.Any(opposingTags.Contains);
                    var hasActive = bookmark.TagLayers.Layer1.Contains(activeTag, StringComparer.Ordinal) ||
                                    bookmark.TagLayers.Layer2.Contains(activeTag, StringComparer.Ordinal);
                    if (hasOpposing && !hasActive)
                    {
                        return false;
                    }
                }

                if (string.Equals(clause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase) &&
                    slotFocus.SpecialistCoverageExclusionGates.Count > 0)
                {
                    foreach (var gate in slotFocus.SpecialistCoverageExclusionGates)
                    {
                        if (!string.IsNullOrWhiteSpace(gate.MatchInCoverageItem) &&
                            clause.CoverageItem.Contains(gate.MatchInCoverageItem, StringComparison.Ordinal) &&
                            gate.RequireAnyTags.Count > 0 &&
                            !gate.RequireAnyTags.Any(cumulativeSet.Contains))
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        // 2) 전 조항 3-Layer 느슨한 책갈피 점수화 (배타 강제 소거 없음)
        var scoredList = new List<ScoredBookmark>();
        var scoreByClauseId = new Dictionary<string, (int Score, bool HasNoUnmatchedLayer3)>(StringComparer.Ordinal);
        var activeSpecialtyCoverageItems = new HashSet<string>(StringComparer.Ordinal);

        foreach (var bm in version.MetadataDocument.ClauseBookmarks)
        {
            if (!IsEligibleClause(bm.ClauseId, out var eligibleClause, out _))
            {
                continue;
            }

            var (score, hasNoUnmatchedLayer3) = CalculateScore(
                bm,
                eligibleClause!,
                cumulativeSet,
                lexicalSet,
                notApplicableFieldIds,
                activeConfirmedTerms,
                scoring);
            var effectiveScore = bm.IsAlwaysOn ? score + 100 : score;
            scoreByClauseId[bm.ClauseId] = (effectiveScore, hasNoUnmatchedLayer3);

            if (bm.IsAlwaysOn || score >= scoring.MinActivationScore)
            {
                scoredList.Add(new ScoredBookmark(bm, effectiveScore, hasNoUnmatchedLayer3));

                // Layer 3 특칙 태그로 직접 점화된 전문 Coverage 조항의 CoverageItem 수집 (예: '3대비급여', '비급여 자기공명영상진단')
                if (eligibleClause is not null &&
                    string.Equals(eligibleClause.ClauseRole, "Coverage", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(eligibleClause.CoverageItem) &&
                    !string.Equals(eligibleClause.CoverageItem, "공통", StringComparison.Ordinal) &&
                    bm.TagLayers.Layer3.Any(cumulativeSet.Contains))
                {
                    activeSpecialtyCoverageItems.Add(eligibleClause.CoverageItem);
                }
            }
        }

        // 동일 전문 CoverageItem 친화도 보정 (도메인 무관):
        // Layer 3 태그로 직접 활성화된 Coverage와 동일한 CoverageItem을 갖는 Exclusion 조항이
        // 일반 상위 보장종목(예: 상해/질병 공통 축을 추가로 달고 있는 일반 면책)에 슬롯이 밀리지 않도록 Layer2 1축(+4) 상당의 친화도 가점 부여
        if (activeSpecialtyCoverageItems.Count > 0 && scoring.Layer2Weight > 0)
        {
            var affinityBoost = scoring.Layer2Weight;
            for (var i = 0; i < scoredList.Count; i++)
            {
                var item = scoredList[i];
                if (version.ClausesById.TryGetValue(item.Guide.ClauseId, out var c) &&
                    string.Equals(c.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(c.CoverageItem) &&
                    activeSpecialtyCoverageItems.Contains(c.CoverageItem))
                {
                    var boostedScore = item.Score + affinityBoost;
                    scoredList[i] = item with { Score = boostedScore };
                    scoreByClauseId[item.Guide.ClauseId] = (boostedScore, item.HasNoUnmatchedLayer3);
                }
            }
        }

        // RE-05: Score 내림차순 -> HasNoUnmatchedLayer3 우선, 동점 구간 내 ScopeId별 라운드로빈 공정 타이브레이커
        var orderedScored = OrderWithScopeFairTieBreak(scoredList, version);

        var maxActiveClauses = engineSettings.MaxActiveClauses > 0
            ? engineSettings.MaxActiveClauses
            : (scoring.DefaultMaxActiveClauses > 0 ? scoring.DefaultMaxActiveClauses : 8);

        var charBudget = engineSettings.MaxActiveClausesCharBudget;
        var selectionHardCap = engineSettings.MaxActivatedClausesHardCap > 0
            ? engineSettings.MaxActivatedClausesHardCap
            : Math.Max(maxActiveClauses, 48);

        List<string> topSelectedIds;
        var bucketFloorReservedIds = new HashSet<string>(StringComparer.Ordinal);
        if (charBudget > 0 && engineSettings.EnableBucketedSlotSelection)
        {
            topSelectedIds = SelectBucketedByCharBudget(
                orderedScored,
                version,
                charBudget,
                selectionHardCap,
                engineSettings.SlotBucketBudgets ?? new SlotBucketBudgetsSettings(),
                bucketFloorReservedIds);
        }
        else if (charBudget > 0)
        {
            topSelectedIds = SelectFlatByCharBudget(orderedScored, version, charBudget, selectionHardCap);
        }
        else
        {
            topSelectedIds = orderedScored
                .Take(maxActiveClauses)
                .Select(x => x.Guide.ClauseId)
                .ToList();
        }

        // isAlwaysOn 조항 보장 포함
        foreach (var item in orderedScored.Where(x => x.Guide.IsAlwaysOn))
        {
            if (!topSelectedIds.Contains(item.Guide.ClauseId, StringComparer.Ordinal))
            {
                topSelectedIds.Add(item.Guide.ClauseId);
            }
        }

        // 3) Sticky Pin 슬림화:
        //    - RE-02: NotSubscribed 확정 특약에 속했던 구형 TriggeredExclusionClauseIds는 시트에서 사전 정리
        //    - 실제 면책이 마킹된 TriggeredExclusionClauseIds는 항상 고정 보호
        //    - 범용 공유 항목(excludeFromStickyPin == true: 내원경위·급여구분 등)으로 인한 무차별 전 조항 고정은 배제하고,
        //      개별 구체 쟁점 항목(excludeFromStickyPin == false)의 sourceClauseIds만 고정하여 깔때기 수렴 보장
        PruneNotSubscribedExclusionMarkers(sheet, version, notSubscribedScopes);

        var stickyPinnedIds = new HashSet<string>(StringComparer.Ordinal);

        // 탐색 턴 경량 목차에서 Stage 2가 원문 열람을 명시 요청한 조항(RequestedClauseIds)은 유효 스코프 내 최우선 보호
        if (sheet.RequestedClauseIds is { Count: > 0 })
        {
            foreach (var reqId in sheet.RequestedClauseIds)
            {
                if (!string.IsNullOrWhiteSpace(reqId) && IsEligibleClause(reqId.Trim(), out _, out _))
                {
                    stickyPinnedIds.Add(reqId.Trim());
                }
            }
        }

        // RE-03: Subscribed 특약의 비해당 근거 Definition 조항 고정 보호
        foreach (var preservedDefId in preservedSubscribedDefinitionIds)
        {
            stickyPinnedIds.Add(preservedDefId);
        }

        // RE-02 & RE-04: 미가입(NotSubscribed) 또는 미확인(Unknown) 특약의 핵심 전제 태그(예: '비급여')가 활성 상태이면서
        // 해당 태그를 담당하는 확정 가입(Subscribed) 또는 미질문(Unasked) 선택특약이 남아있지 않을 때,
        // 필수 계약(isMandatory) 내 해당 태그를 다루는 면책·라우팅 조항(예: 기본형 제4조의2)을 원문 근거로 자동 보호
        var unknownScopes = sheet.ContractContext.RiderStates
            .Where(kvp => kvp.Value == RiderSubscriptionState.Unknown)
            .Select(kvp => kvp.Key)
            .ToHashSet(StringComparer.Ordinal);
        var nonConfirmedRiderScopes = notSubscribedScopes
            .Union(unknownScopes, StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);

        if (nonConfirmedRiderScopes.Count > 0)
        {
            var activeVersionScopes = contract.GetActiveScopesForVersion(version.VersionInfo.VersionId);
            var remainingEligibleRiderTags = activeVersionScopes
                .Where(s => !s.IsMandatory &&
                            !nonConfirmedRiderScopes.Contains(s.ScopeId) &&
                            !suppressedScopeViolations.ContainsKey(s.ScopeId))
                .SelectMany(s => s.Prerequisites)
                .SelectMany(p => p.ReopenWhenDirectTagIn)
                .ToHashSet(StringComparer.Ordinal);

            var uncoveredNotSubscribedTags = activeVersionScopes
                .Where(s => nonConfirmedRiderScopes.Contains(s.ScopeId))
                .SelectMany(s => s.Prerequisites)
                .SelectMany(p => p.ReopenWhenDirectTagIn)
                .Where(t => cumulativeSet.Contains(t) && !remainingEligibleRiderTags.Contains(t))
                .ToHashSet(StringComparer.Ordinal);

            if (uncoveredNotSubscribedTags.Count > 0)
            {
                var mandatoryScopeIds = activeVersionScopes
                    .Where(s => s.IsMandatory)
                    .Select(s => s.ScopeId)
                    .ToHashSet(StringComparer.Ordinal);

                foreach (var bm in version.MetadataDocument.ClauseBookmarks)
                {
                    if (!version.ClausesById.TryGetValue(bm.ClauseId, out var c) ||
                        !mandatoryScopeIds.Contains(c.ScopeId) ||
                        !string.Equals(c.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (bm.TagLayers.Layer2.Any(uncoveredNotSubscribedTags.Contains) ||
                        bm.TagLayers.Layer3.Any(uncoveredNotSubscribedTags.Contains))
                    {
                        stickyPinnedIds.Add(bm.ClauseId);
                    }
                }
            }
        }

        foreach (var field in sheet.Fields)
        {
            if (field.Status == SheetFieldStatus.NotApplicable)
            {
                continue;
            }

            foreach (var exclusionClauseId in field.TriggeredExclusionClauseIds)
            {
                if (IsEligibleClause(exclusionClauseId, out _, out _))
                {
                    stickyPinnedIds.Add(exclusionClauseId);
                }
            }

            var isBroadSharedField = templates is not null &&
                                     templates.SheetFieldsById.TryGetValue(field.FieldId, out var tpl) &&
                                     tpl.ExcludeFromStickyPin;
            if (isBroadSharedField)
            {
                continue;
            }

            foreach (var sourceClauseId in field.SourceClauseIds)
            {
                if (IsEligibleClause(sourceClauseId, out _, out _))
                {
                    stickyPinnedIds.Add(sourceClauseId);
                }
            }
        }

        // 4) 합집합 조립: Top Selected ∪ Sticky Pin ∪ linkedClauseIds
        var activatedIdList = new List<string>(topSelectedIds);
        var linkedAddedIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var stickyId in stickyPinnedIds)
        {
            if (!activatedIdList.Contains(stickyId, StringComparer.Ordinal))
            {
                activatedIdList.Add(stickyId);
            }
        }

        var linkSources = activatedIdList.ToList();
        foreach (var sourceId in linkSources)
        {
            if (!version.BookmarksById.TryGetValue(sourceId, out var guide))
            {
                continue;
            }

            foreach (var linkedId in guide.LinkedClauseIds)
            {
                if (IsEligibleClause(linkedId, out _, out _) &&
                    !activatedIdList.Contains(linkedId, StringComparer.Ordinal))
                {
                    activatedIdList.Add(linkedId);
                    linkedAddedIds.Add(linkedId);
                }
            }
        }

        // 5) 여유 안전 상한 적용 (설정 > 0일 때, Sticky/AlwaysOn 및 3버킷 최소 보장 선배정 조항을 우선 보호하고 비핵심 초과분만 트리밍)
        var hardCap = engineSettings.MaxActivatedClausesHardCap;
        if (hardCap > 0 && activatedIdList.Count > hardCap)
        {
            activatedIdList = ApplySafetyCap(activatedIdList, version, stickyPinnedIds, bucketFloorReservedIds, scoreByClauseId, hardCap);
        }

        // 6) ActiveClauseContext 생성 및 논리 순서 정렬: Definition → Coverage → Limit → Exclusion
        var activeContexts = new List<ActiveClauseContext>();
        foreach (var clauseId in activatedIdList)
        {
            if (!version.ClausesById.TryGetValue(clauseId, out var clause) ||
                !version.BookmarksById.TryGetValue(clauseId, out var bookmark))
            {
                continue;
            }

            var (score, hasNoUnmatchedLayer3) = scoreByClauseId.TryGetValue(clauseId, out var metrics)
                ? metrics
                : (0, bookmark.TagLayers.Layer3.Count == 0);

            activeContexts.Add(new ActiveClauseContext
            {
                Clause = clause,
                Bookmark = bookmark,
                ActivationScore = score,
                HasNoUnmatchedLayer3 = hasNoUnmatchedLayer3,
                IsStickyPinned = stickyPinnedIds.Contains(clauseId),
                IsLinked = linkedAddedIds.Contains(clauseId),
                IsAlwaysOn = bookmark.IsAlwaysOn,
                LogicalOrderRank = GetLogicalOrderRank(clause.ClauseRole)
            });
        }

        var orderedActiveContexts = activeContexts
            .OrderBy(c => c.LogicalOrderRank)
            .ThenByDescending(c => c.ActivationScore)
            .ThenBy(c => c.Clause.ClauseId, StringComparer.Ordinal)
            .ToList();

        // 7) Q1.3: NotSubscribed 특약 조항에만 독점 연결되어 있던 Pending 시트 항목 자동 NotApplicable 마감
        var autoClosedPendingFields = AutoCloseExclusiveNotSubscribedPendingFields(
            sheet,
            version,
            notSubscribedScopes,
            orderedActiveContexts);

        sheet.ActivatedClauseIds = orderedActiveContexts.Select(c => c.Clause.ClauseId).ToList();

        return new ClauseActivationResult
        {
            DirectTags = directTurnTags,
            ImpliedAddedTags = impliedAddedTags,
            CumulativeTags = cumulativeTags,
            ActiveClauses = orderedActiveContexts,
            ExcludedByNotSubscribedClauseIds = excludedByNotSubscribed,
            AutoClosedPendingFieldIds = autoClosedPendingFields
        };
    }

    public static int GetLogicalOrderRank(string? clauseRole)
    {
        if (string.IsNullOrWhiteSpace(clauseRole))
        {
            return 4;
        }

        return clauseRole.Trim().ToLowerInvariant() switch
        {
            "definition" => 0,
            "coverage" => 1,
            "limit" => 2,
            "exclusion" => 3,
            _ => 4
        };
    }

    public enum ClauseSlotBucket
    {
        CoverageAndLimit = 0,
        Exclusion = 1,
        ProcedureAndSpecial = 2
    }

    public static ClauseSlotBucket GetSlotBucket(string? clauseRole)
    {
        if (string.IsNullOrWhiteSpace(clauseRole))
        {
            return ClauseSlotBucket.ProcedureAndSpecial;
        }

        return clauseRole.Trim().ToLowerInvariant() switch
        {
            "definition" or "coverage" or "limit" => ClauseSlotBucket.CoverageAndLimit,
            "exclusion" => ClauseSlotBucket.Exclusion,
            _ => ClauseSlotBucket.ProcedureAndSpecial
        };
    }

    private static List<string> SelectFlatByCharBudget(
        IReadOnlyList<ScoredBookmark> orderedScored,
        PolicyVersionPackage version,
        int charBudget,
        int selectionHardCap)
    {
        var selected = new List<string>();
        var accumulatedChars = 0;
        foreach (var item in orderedScored)
        {
            if (selected.Count >= selectionHardCap || accumulatedChars >= charBudget)
            {
                break;
            }

            var clauseLen = GetClauseTextLength(version, item.Guide.ClauseId);
            if (selected.Count > 0 && accumulatedChars + clauseLen > charBudget)
            {
                continue;
            }

            selected.Add(item.Guide.ClauseId);
            accumulatedChars += clauseLen;
        }

        return selected;
    }

    /// <summary>
    /// 역할별 3버킷(보장·정의·한도 / 면책·예외 단서 / 계약 특칙·절차) 최소 보장 예산(Reserved Floor) 선배정 후,
    /// 미사용·잔여 예산을 공유 풀(Shared Overflow)로 합산해 전체 고득점 순으로 유연 배분합니다.
    /// </summary>
    private static List<string> SelectBucketedByCharBudget(
        IReadOnlyList<ScoredBookmark> orderedScored,
        PolicyVersionPackage version,
        int totalCharBudget,
        int selectionHardCap,
        SlotBucketBudgetsSettings bucketSettings,
        HashSet<string> floorReservedIds)
    {
        var covFloor = Math.Max(0, bucketSettings.CoverageAndLimitMinChars);
        var exclFloor = Math.Max(0, bucketSettings.ExclusionMinChars);
        var procFloor = Math.Max(0, bucketSettings.ProcedureAndSpecialMinChars);
        var sumFloor = covFloor + exclFloor + procFloor;

        if (sumFloor > totalCharBudget && sumFloor > 0)
        {
            var scale = (double)totalCharBudget / sumFloor;
            covFloor = (int)(covFloor * scale);
            exclFloor = (int)(exclFloor * scale);
            procFloor = Math.Max(0, totalCharBudget - covFloor - exclFloor);
        }

        var bucketFloors = new Dictionary<ClauseSlotBucket, int>
        {
            [ClauseSlotBucket.CoverageAndLimit] = covFloor,
            [ClauseSlotBucket.Exclusion] = exclFloor,
            [ClauseSlotBucket.ProcedureAndSpecial] = procFloor
        };

        var selected = new List<string>();
        var selectedSet = new HashSet<string>(StringComparer.Ordinal);
        var totalUsedChars = 0;

        // Pass A: 역할별 3버킷 최소 보장 예산 독립 선배정 (짧은 면책 조항 다수가 selectionHardCap을 선점해 절차·특칙 버킷을 굶기지 않도록 ProcedureAndSpecial을 Exclusion보다 먼저 배정)
        foreach (var bucket in new[]
                 {
                     ClauseSlotBucket.CoverageAndLimit,
                     ClauseSlotBucket.ProcedureAndSpecial,
                     ClauseSlotBucket.Exclusion
                 })
        {
            var floor = bucketFloors[bucket];
            if (floor <= 0)
            {
                continue;
            }

            var bucketUsedChars = 0;
            foreach (var item in orderedScored)
            {
                if (selected.Count >= selectionHardCap || bucketUsedChars >= floor || totalUsedChars >= totalCharBudget)
                {
                    break;
                }

                if (selectedSet.Contains(item.Guide.ClauseId))
                {
                    continue;
                }

                var role = version.ClausesById.TryGetValue(item.Guide.ClauseId, out var cl) ? cl.ClauseRole : null;
                if (GetSlotBucket(role) != bucket)
                {
                    continue;
                }

                var clauseLen = GetClauseTextLength(version, item.Guide.ClauseId);
                if (totalUsedChars + clauseLen > totalCharBudget)
                {
                    continue;
                }

                // 버킷 첫 조항이 버킷 최소 예산보다 크더라도 전체 잔여 예산 안에 들어오면 최소 1개는 보존
                if (bucketUsedChars > 0 && bucketUsedChars + clauseLen > floor)
                {
                    continue;
                }

                selected.Add(item.Guide.ClauseId);
                selectedSet.Add(item.Guide.ClauseId);
                floorReservedIds.Add(item.Guide.ClauseId);
                bucketUsedChars += clauseLen;
                totalUsedChars += clauseLen;
            }
        }

        // Pass B: 미사용 버킷 잔여분 + 공유 풀을 합쳐 전체 고득점 순으로 유연 채움
        foreach (var item in orderedScored)
        {
            if (selected.Count >= selectionHardCap || totalUsedChars >= totalCharBudget)
            {
                break;
            }

            if (selectedSet.Contains(item.Guide.ClauseId))
            {
                continue;
            }

            var clauseLen = GetClauseTextLength(version, item.Guide.ClauseId);
            if (selected.Count > 0 && totalUsedChars + clauseLen > totalCharBudget)
            {
                continue;
            }

            selected.Add(item.Guide.ClauseId);
            selectedSet.Add(item.Guide.ClauseId);
            totalUsedChars += clauseLen;
        }

        return selected;
    }

    private static int GetClauseTextLength(PolicyVersionPackage version, string clauseId)
        => version.ClausesById.TryGetValue(clauseId, out var cl) && !string.IsNullOrEmpty(cl.Text)
            ? cl.Text.Length
            : 0;

    private static (int Score, bool HasNoUnmatchedLayer3) CalculateScore(
        ClauseBookmarkGuide bm,
        NormalizedClause clause,
        HashSet<string> cumulativeTags,
        HashSet<string> lexicalTags,
        HashSet<string> notApplicableFieldIds,
        IReadOnlyList<string> confirmedMatchedTerms,
        ScoringRules scoring)
    {
        var score = 0;
        var anyLayer3Matched = bm.TagLayers.Layer3.Any(cumulativeTags.Contains);
        var hasNoUnmatchedLayer3 = bm.TagLayers.Layer3.Count == 0 || anyLayer3Matched;
        var capLayer1ToBestSingle = scoring.CapLayer1WhenLayer3Unmatched && !hasNoUnmatchedLayer3;

        var bestLayer1Hit = 0;
        foreach (var t1 in bm.TagLayers.Layer1)
        {
            if (cumulativeTags.Contains(t1))
            {
                var hitScore = scoring.Layer1Weight + (lexicalTags.Contains(t1) ? scoring.LexicalMatchBoost : 0);
                if (capLayer1ToBestSingle)
                {
                    bestLayer1Hit = Math.Max(bestLayer1Hit, hitScore);
                }
                else
                {
                    score += hitScore;
                }
            }
        }

        score += bestLayer1Hit;

        foreach (var t2 in bm.TagLayers.Layer2)
        {
            if (cumulativeTags.Contains(t2))
            {
                score += scoring.Layer2Weight + (lexicalTags.Contains(t2) ? scoring.LexicalMatchBoost : 0);
            }
        }

        foreach (var t3 in bm.TagLayers.Layer3)
        {
            if (cumulativeTags.Contains(t3))
            {
                score += scoring.Layer3Weight + (lexicalTags.Contains(t3) ? scoring.LexicalMatchBoost : 0);
            }
        }

        // 1) LLM이 문맥 검증 후 채택한 matchedTerm이 실제 조항 원문에 직접 등장하면 가점 (광범위 태그 내 핀포인트 승격)
        if (scoring.DirectTermInClauseBoost > 0 &&
            score > 0 &&
            confirmedMatchedTerms.Count > 0 &&
            !string.IsNullOrWhiteSpace(clause.Text) &&
            confirmedMatchedTerms.Any(term => clause.Text.Contains(term, StringComparison.OrdinalIgnoreCase)))
        {
            score += scoring.DirectTermInClauseBoost;
        }

        // 2) Layer 3 전용 트리거가 명시된 면책 조항이 미점화 상태일 때 감점해 실제 켜진 쟁점에 예산 양보
        if (scoring.UnmatchedLayer3ExclusionPenalty > 0 &&
            !hasNoUnmatchedLayer3 &&
            string.Equals(clause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase))
        {
            score = Math.Max(0, score - scoring.UnmatchedLayer3ExclusionPenalty);
        }

        // 3) 연결된 모든 시트 항목이 이미 NotApplicable로 마감된 조항은 감점해 후순위 조항에 슬롯 양보 (Filled는 보존)
        if (scoring.NotApplicableFieldPenalty > 0 &&
            bm.RequiredFieldIds.Count > 0 &&
            notApplicableFieldIds.Count > 0 &&
            bm.RequiredFieldIds.All(notApplicableFieldIds.Contains))
        {
            score = Math.Max(0, score - scoring.NotApplicableFieldPenalty);
        }

        return (score, hasNoUnmatchedLayer3);
    }

    private static List<string> ApplySafetyCap(
        List<string> candidateIds,
        PolicyVersionPackage version,
        HashSet<string> stickyPinnedIds,
        HashSet<string> bucketFloorReservedIds,
        Dictionary<string, (int Score, bool HasNoUnmatchedLayer3)> scoreByClauseId,
        int hardCap)
    {
        var protectedIds = new List<string>();
        var trimmableIds = new List<string>();

        foreach (var id in candidateIds)
        {
            var isAlwaysOn = version.BookmarksById.TryGetValue(id, out var bm) && bm.IsAlwaysOn;
            if (stickyPinnedIds.Contains(id) || isAlwaysOn)
            {
                protectedIds.Add(id);
            }
            else
            {
                trimmableIds.Add(id);
            }
        }

        var remainingSlots = Math.Max(0, hardCap - protectedIds.Count);
        var keptTrimmable = trimmableIds
            .OrderByDescending(id => bucketFloorReservedIds.Contains(id))
            .ThenByDescending(id => scoreByClauseId.TryGetValue(id, out var m) ? m.Score : 0)
            .ThenByDescending(id => scoreByClauseId.TryGetValue(id, out var m) && m.HasNoUnmatchedLayer3)
            .Take(remainingSlots);

        return protectedIds.Concat(keptTrimmable).ToList();
    }

    private static void PruneNotSubscribedExclusionMarkers(
        ConsultationSheet sheet,
        PolicyVersionPackage version,
        HashSet<string> notSubscribedScopes)
    {
        if (notSubscribedScopes.Count == 0)
        {
            return;
        }

        foreach (var field in sheet.Fields)
        {
            if (field.TriggeredExclusionClauseIds.Count == 0)
            {
                continue;
            }

            var removedCount = field.TriggeredExclusionClauseIds.RemoveAll(cid =>
                version.ClausesById.TryGetValue(cid, out var clause) &&
                notSubscribedScopes.Contains(clause.ScopeId));

            if (removedCount > 0 && field.TriggeredExclusionClauseIds.Count == 0)
            {
                field.TriggersExclusion = false;
            }
        }
    }

    private static List<string> AutoCloseExclusiveNotSubscribedPendingFields(
        ConsultationSheet sheet,
        PolicyVersionPackage version,
        HashSet<string> notSubscribedScopes,
        IReadOnlyList<ActiveClauseContext> activeClauses)
    {
        var closedFieldIds = new List<string>();
        if (notSubscribedScopes.Count == 0)
        {
            return closedFieldIds;
        }

        var activeRequiredFieldIds = activeClauses
            .SelectMany(c => c.Bookmark.RequiredFieldIds)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var field in sheet.Fields)
        {
            if (field.Status != SheetFieldStatus.Pending || field.SourceClauseIds.Count == 0)
            {
                continue;
            }

            // 다른 활성 조항에서도 요구되는 공유 항목이라면 유지
            if (activeRequiredFieldIds.Contains(field.FieldId))
            {
                continue;
            }

            var allSourcesNotSubscribed = field.SourceClauseIds.All(cid =>
                version.ClausesById.TryGetValue(cid, out var clause) &&
                notSubscribedScopes.Contains(clause.ScopeId));

            if (allSourcesNotSubscribed)
            {
                field.Status = SheetFieldStatus.NotApplicable;
                field.RecordedContent = "선택특약 미가입 확정으로 확인 불필요";
                field.ConflictingContent = null;
                field.TriggersExclusion = false;
                field.TriggeredExclusionClauseIds.Clear();
                closedFieldIds.Add(field.FieldId);
            }
        }

        return closedFieldIds;
    }

    private static List<ScoredBookmark> OrderWithScopeFairTieBreak(
        List<ScoredBookmark> scoredList,
        PolicyVersionPackage version)
    {
        var result = new List<ScoredBookmark>(scoredList.Count);
        var tieGroups = scoredList
            .GroupBy(x => (x.Score, x.HasNoUnmatchedLayer3))
            .OrderByDescending(g => g.Key.Score)
            .ThenByDescending(g => g.Key.HasNoUnmatchedLayer3);

        foreach (var tieGroup in tieGroups)
        {
            var scopeQueues = tieGroup
                .GroupBy(x => version.ClausesById.TryGetValue(x.Guide.ClauseId, out var c) ? c.ScopeId : string.Empty, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new Queue<ScoredBookmark>(g.OrderBy(x => x.Guide.ClauseId, StringComparer.Ordinal)))
                .ToList();

            var anyRemaining = true;
            while (anyRemaining)
            {
                anyRemaining = false;
                foreach (var queue in scopeQueues)
                {
                    if (queue.Count > 0)
                    {
                        result.Add(queue.Dequeue());
                        anyRemaining = true;
                    }
                }
            }
        }

        return result;
    }

    private sealed record ScoredBookmark(
        ClauseBookmarkGuide Guide,
        int Score,
        bool HasNoUnmatchedLayer3);
}
