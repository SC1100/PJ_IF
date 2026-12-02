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
        DomainMasterTemplates? templates = null)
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

        // 1) NotSubscribed 확정 특약 + 전제조건 일시 보류(Suppressed) 특약 scopeId 집합
        //    (단, Suppressed는 RiderStates 원본을 건드리지 않으므로 이용자 번복·추가 시 즉시 복구됨)
        var notSubscribedScopes = sheet.ContractContext.RiderStates
            .Where(kvp => kvp.Value == RiderSubscriptionState.NotSubscribed)
            .Select(kvp => kvp.Key)
            .ToHashSet(StringComparer.Ordinal);

        var directTurnSet = directTurnTags.ToHashSet(StringComparer.Ordinal);
        var suppressedScopes = ScopePrerequisiteEvaluator.GetTemporarilySuppressedScopes(
            contract,
            sheet,
            directTurnSet);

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

            if (suppressedScopes.Contains(clause.ScopeId))
            {
                return false;
            }

            return true;
        }

        // 2) 전 조항 3-Layer 느슨한 책갈피 점수화 (배타 강제 소거 없음)
        var scoredList = new List<ScoredBookmark>();
        var scoreByClauseId = new Dictionary<string, (int Score, bool HasNoUnmatchedLayer3)>(StringComparer.Ordinal);

        foreach (var bm in version.MetadataDocument.ClauseBookmarks)
        {
            if (!IsEligibleClause(bm.ClauseId, out _, out _))
            {
                continue;
            }

            var (score, hasNoUnmatchedLayer3) = CalculateScore(bm, cumulativeSet, lexicalSet, scoring);
            var effectiveScore = bm.IsAlwaysOn ? score + 100 : score;
            scoreByClauseId[bm.ClauseId] = (effectiveScore, hasNoUnmatchedLayer3);

            if (bm.IsAlwaysOn || score >= scoring.MinActivationScore)
            {
                scoredList.Add(new ScoredBookmark(bm, effectiveScore, hasNoUnmatchedLayer3));
            }
        }

        // 최신 RecallSimulator와 동일한 타이브레이커: Score 내림차순 -> HasNoUnmatchedLayer3 우선
        var orderedScored = scoredList
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.HasNoUnmatchedLayer3)
            .ThenBy(x => x.Guide.ClauseId, StringComparer.Ordinal)
            .ToList();

        var maxActiveClauses = engineSettings.MaxActiveClauses > 0
            ? engineSettings.MaxActiveClauses
            : (scoring.DefaultMaxActiveClauses > 0 ? scoring.DefaultMaxActiveClauses : 8);

        var topSelectedIds = orderedScored
            .Take(maxActiveClauses)
            .Select(x => x.Guide.ClauseId)
            .ToList();

        // isAlwaysOn 조항 보장 포함
        foreach (var item in orderedScored.Where(x => x.Guide.IsAlwaysOn))
        {
            if (!topSelectedIds.Contains(item.Guide.ClauseId, StringComparer.Ordinal))
            {
                topSelectedIds.Add(item.Guide.ClauseId);
            }
        }

        // 3) Sticky Pin 슬림화:
        //    - 실제 면책이 마킹된 TriggeredExclusionClauseIds는 항상 고정 보호
        //    - 범용 공유 항목(excludeFromStickyPin == true: 내원경위·급여구분 등)으로 인한 무차별 전 조항 고정은 배제하고,
        //      개별 구체 쟁점 항목(excludeFromStickyPin == false)의 sourceClauseIds만 고정하여 깔때기 수렴 보장
        var stickyPinnedIds = new HashSet<string>(StringComparer.Ordinal);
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

        // 5) 여유 안전 상한 적용 (설정 > 0일 때, Sticky/AlwaysOn은 보호하고 비핵심 초과분만 트리밍)
        var hardCap = engineSettings.MaxActivatedClausesHardCap;
        if (hardCap > 0 && activatedIdList.Count > hardCap)
        {
            activatedIdList = ApplySafetyCap(activatedIdList, version, stickyPinnedIds, scoreByClauseId, hardCap);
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

    private static (int Score, bool HasNoUnmatchedLayer3) CalculateScore(
        ClauseBookmarkGuide bm,
        HashSet<string> cumulativeTags,
        HashSet<string> lexicalTags,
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

        return (score, hasNoUnmatchedLayer3);
    }

    private static List<string> ApplySafetyCap(
        List<string> candidateIds,
        PolicyVersionPackage version,
        HashSet<string> stickyPinnedIds,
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
            .OrderByDescending(id => scoreByClauseId.TryGetValue(id, out var m) ? m.Score : 0)
            .ThenByDescending(id => scoreByClauseId.TryGetValue(id, out var m) && m.HasNoUnmatchedLayer3)
            .Take(remainingSlots);

        return protectedIds.Concat(keptTrimmable).ToList();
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

    private sealed record ScoredBookmark(
        ClauseBookmarkGuide Guide,
        int Score,
        bool HasNoUnmatchedLayer3);
}
