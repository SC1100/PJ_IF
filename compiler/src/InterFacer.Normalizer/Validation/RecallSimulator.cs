using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Models;
using InterFacer.Normalizer.Options;

namespace InterFacer.Normalizer.Validation;

/// <summary>
/// Stage N6b 구현체: 업로드된 공통 템플릿(sheet_field_template, normalization_rules)과
/// 정규화된 계약 패키지(active_menu.json, metadata.json)를 함께 참조하여
/// 배타 강제 소거 없는 순수 책갈피 활성화 및 C# SheetComposer 최소 상담 시트 조립을 시뮬레이션한다.
/// </summary>
public sealed class RecallSimulator : IRecallSimulator
{
    private readonly ScoringConfig _scoring;
    private readonly SlotFocusRulesConfig? _slotFocusRules;

    public RecallSimulator(NormalizationRulesConfig rulesConfig)
    {
        _scoring = rulesConfig.Scoring;
        _slotFocusRules = rulesConfig.SlotFocusRules;
    }

    public List<GoldenQuerySimulationResult> RunSuite(
        GoldenQuerySuiteDocument suite,
        NormalizedPolicyPackage package,
        SheetFieldTemplateDocument sheetFieldTemplate)
    {
        var activeMenu = package.ActiveMenu;
        var matcher = new KeywordTagMatcher(activeMenu);
        var maxClauses = suite.MaxActiveClauses > 0
            ? suite.MaxActiveClauses
            : _scoring.DefaultMaxActiveClauses;

        var validFieldIds = sheetFieldTemplate.Fields
            .Select(f => f.FieldId)
            .ToHashSet(StringComparer.Ordinal);

        var bookmarksById = package.Metadata.ClauseBookmarks
            .ToDictionary(b => b.ClauseId, StringComparer.Ordinal);
        var clausesById = package.Clauses.Clauses
            .ToDictionary(c => c.ClauseId, StringComparer.Ordinal);

        var results = new List<GoldenQuerySimulationResult>();

        foreach (var query in suite.Queries)
        {
            // 1) 계약 전용 active_menu.json 기반 0-토큰 단일명사·질병코드 선매칭
            var lexicalTags = matcher.MatchUtterance(query.UserUtterance).ToList();
            var lexicalSet = new HashSet<string>(lexicalTags, StringComparer.Ordinal);

            // 2) Stage 1 LLM 선택 결과에 대한 닫힌 집합 화이트리스트 가드레일 적용
            var (allowedSemanticTags, droppedSemanticTags) = ActiveMenuWhitelistGuard.FilterAllowedTags(
                query.SimulatedStage1SemanticTags,
                activeMenu);

            var directTags = lexicalTags
                .Concat(allowedSemanticTags)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            // 3) active_menu.json 내 implies 확정 함의 C# 0ms 확장
            var (combinedTags, impliedAdded) = KeywordTagMatcher.ExpandImpliedTags(
                directTags,
                activeMenu);
            var combinedSet = new HashSet<string>(combinedTags, StringComparer.Ordinal);

            // 4) 런타임 ClauseActivationEngine과 동일한 SlotFocusRules + 3-Layer 책갈피 점수화 + RE-05 ScopeId 라운드로빈
            var activeExclusiveAxes = new List<(string ActiveTag, HashSet<string> OpposingTags)>();
            if (_slotFocusRules is { Enabled: true } && _slotFocusRules.MutuallyExclusiveAxisGroups.Count > 0)
            {
                foreach (var group in _slotFocusRules.MutuallyExclusiveAxisGroups)
                {
                    if (group is null || group.Count < 2) continue;
                    var matchedInGroup = group
                        .Where(t => !string.IsNullOrWhiteSpace(t) && combinedSet.Contains(t))
                        .Distinct(StringComparer.Ordinal)
                        .ToList();
                    if (matchedInGroup.Count == 1)
                    {
                        var activeTag = matchedInGroup[0];
                        var opposing = group
                            .Where(t => !string.IsNullOrWhiteSpace(t) && !string.Equals(t, activeTag, StringComparison.Ordinal))
                            .ToHashSet(StringComparer.Ordinal);
                        if (opposing.Count > 0) activeExclusiveAxes.Add((activeTag, opposing));
                    }
                }
            }

            bool PassesSlotFocus(ClauseBookmarkGuide bm)
            {
                if (_slotFocusRules is not { Enabled: true } || bm.IsAlwaysOn)
                {
                    return true;
                }

                if (!clausesById.TryGetValue(bm.ClauseId, out var clause))
                {
                    return false;
                }

                foreach (var (activeTag, opposingTags) in activeExclusiveAxes)
                {
                    var hasOpposing = bm.TagLayers.Layer1.Any(opposingTags.Contains) ||
                                      bm.TagLayers.Layer2.Any(opposingTags.Contains);
                    var hasActive = bm.TagLayers.Layer1.Contains(activeTag, StringComparer.Ordinal) ||
                                    bm.TagLayers.Layer2.Contains(activeTag, StringComparer.Ordinal);
                    if (hasOpposing && !hasActive)
                    {
                        return false;
                    }
                }

                if (string.Equals(clause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase) &&
                    _slotFocusRules.SpecialistCoverageExclusionGates.Count > 0)
                {
                    foreach (var gate in _slotFocusRules.SpecialistCoverageExclusionGates)
                    {
                        if (!string.IsNullOrWhiteSpace(gate.MatchInCoverageItem) &&
                            clause.CoverageItem.Contains(gate.MatchInCoverageItem, StringComparison.Ordinal) &&
                            gate.RequireAnyTags.Count > 0 &&
                            !gate.RequireAnyTags.Any(combinedSet.Contains))
                        {
                            return false;
                        }
                    }
                }

                return true;
            }

            var scored = new List<(ClauseBookmarkGuide Guide, int Score, bool HasNoUnmatchedLayer3)>();

            foreach (var bm in package.Metadata.ClauseBookmarks)
            {
                if (!PassesSlotFocus(bm))
                {
                    continue;
                }

                var score = 0;
                var anyLayer3Matched = bm.TagLayers.Layer3.Any(combinedSet.Contains);
                var hasNoUnmatchedLayer3 = bm.TagLayers.Layer3.Count == 0 || anyLayer3Matched;
                var capLayer1ToBestSingle = _scoring.CapLayer1WhenLayer3Unmatched &&
                                            !hasNoUnmatchedLayer3;

                var bestLayer1Hit = 0;
                foreach (var t1 in bm.TagLayers.Layer1)
                {
                    if (combinedSet.Contains(t1))
                    {
                        var hitScore = _scoring.Layer1Weight + (lexicalSet.Contains(t1) ? _scoring.LexicalMatchBoost : 0);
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
                    if (combinedSet.Contains(t2))
                    {
                        score += _scoring.Layer2Weight + (lexicalSet.Contains(t2) ? _scoring.LexicalMatchBoost : 0);
                    }
                }

                foreach (var t3 in bm.TagLayers.Layer3)
                {
                    if (combinedSet.Contains(t3))
                    {
                        score += _scoring.Layer3Weight + (lexicalSet.Contains(t3) ? _scoring.LexicalMatchBoost : 0);
                    }
                }

                if (bm.IsAlwaysOn || score >= _scoring.MinActivationScore)
                {
                    scored.Add((bm, bm.IsAlwaysOn ? score + 100 : score, hasNoUnmatchedLayer3));
                }
            }

            var orderedScored = OrderWithScopeFairTieBreak(scored, clausesById);

            var topSelected = orderedScored
                .Take(maxClauses)
                .Select(x => x.Guide.ClauseId)
                .ToList();

            var activatedIds = new List<string>(topSelected);
            foreach (var id in topSelected)
            {
                if (bookmarksById.TryGetValue(id, out var guide))
                {
                    foreach (var linkedId in guide.LinkedClauseIds)
                    {
                        if (bookmarksById.TryGetValue(linkedId, out var linkedBm) &&
                            PassesSlotFocus(linkedBm) &&
                            !activatedIds.Contains(linkedId, StringComparer.Ordinal))
                        {
                            activatedIds.Add(linkedId);
                        }
                    }
                }
            }

            var activeGuides = activatedIds
                .Where(bookmarksById.ContainsKey)
                .Select(id => bookmarksById[id])
                .ToList();

            // 5) SheetComposer 시뮬레이션 (런타임과 동일): Layer 1/3 토픽 매칭 핵심 조항(및 AlwaysOn·순수 L2 정의 조항) 기준으로 최소 시트 조립
            static bool IsTopicGrounded(ClauseBookmarkGuide g, HashSet<string> activatedTags)
            {
                if (g.IsAlwaysOn)
                {
                    return true;
                }

                if (g.TagLayers.Layer1.Count == 0 && g.TagLayers.Layer3.Count == 0)
                {
                    return true;
                }

                return g.TagLayers.Layer1.Any(activatedTags.Contains) ||
                       g.TagLayers.Layer3.Any(activatedTags.Contains);
            }

            var topicGroundedGuides = activeGuides
                .Where(g => IsTopicGrounded(g, combinedSet))
                .ToList();

            var composingGuides = topicGroundedGuides.Count > 0
                ? topicGroundedGuides
                : activeGuides;

            var assembledFields = composingGuides
                .SelectMany(g => g.RequiredFieldIds)
                .Where(validFieldIds.Contains)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var unresolvedQuestionTags = activeGuides
                .SelectMany(g => g.TagLayers.Layer3.Concat(g.TagLayers.Layer2))
                .Where(t => !combinedSet.Contains(t))
                .Distinct(StringComparer.Ordinal)
                .Take(5)
                .ToList();

            var missing = query.ExpectedClauseIds
                .Where(exp => !activatedIds.Contains(exp, StringComparer.Ordinal))
                .ToList();

            var hitForbiddenTags = query.ExpectedForbiddenTags
                .Where(f => combinedSet.Contains(f))
                .ToList();

            var detectedIssues = activeGuides
                .SelectMany(g => g.IssuePatternIds)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var triggeredStatutes = activeGuides
                .SelectMany(g => g.StatuteRefIds)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var topExclusion = activeGuides
                .FirstOrDefault(g => query.ExpectedClauseIds.Contains(g.ClauseId, StringComparer.Ordinal) && g.ExclusionMode != "None")
                ?? orderedScored
                    .Select(x => x.Guide)
                    .FirstOrDefault(g => g.ExclusionMode != "None");

            var shortCircuitBlocked = topExclusion?.ExclusionMode == "ConditionalWithException" ||
                                      topExclusion?.ExclusionScope == "ItemSpecific";

            string? failureReason = null;
            if (hitForbiddenTags.Count > 0)
            {
                failureReason = $"오작동 금지 태그가 활성화됨: {string.Join(", ", hitForbiddenTags)}";
            }
            else if (missing.Count > 0)
            {
                failureReason = $"기대 조항 미활성화: {string.Join(", ", missing)}";
            }
            else if (assembledFields.Count == 0)
            {
                failureReason = "조립된 최소 상담 시트 항목(assembledSheetFieldIds)이 비어 있음";
            }
            else if (!string.IsNullOrWhiteSpace(query.ExpectedExclusionModeForTopExclusion) &&
                     topExclusion != null &&
                     !string.Equals(topExclusion.ExclusionMode, query.ExpectedExclusionModeForTopExclusion, StringComparison.Ordinal))
            {
                failureReason = $"최상위 면책 조항 ExclusionMode 불일치 (기대: {query.ExpectedExclusionModeForTopExclusion}, 실제: {topExclusion.ExclusionMode})";
            }
            else if (!string.IsNullOrWhiteSpace(query.ExpectedExclusionScopeForTopExclusion) &&
                     topExclusion != null &&
                     !string.Equals(topExclusion.ExclusionScope, query.ExpectedExclusionScopeForTopExclusion, StringComparison.Ordinal))
            {
                failureReason = $"최상위 면책 조항 ExclusionScope 불일치 (기대: {query.ExpectedExclusionScopeForTopExclusion}, 실제: {topExclusion.ExclusionScope})";
            }
            else if (query.ExpectedIssuePatternIds.Any(req => !detectedIssues.Contains(req, StringComparer.Ordinal)))
            {
                var missedIssues = query.ExpectedIssuePatternIds.Where(req => !detectedIssues.Contains(req, StringComparer.Ordinal));
                failureReason = $"기대 실무쟁점 포착 누락: {string.Join(", ", missedIssues)}";
            }

            results.Add(new GoldenQuerySimulationResult
            {
                CaseId = query.CaseId,
                UserUtterance = query.UserUtterance,
                Passed = failureReason == null,
                LexicalMatchedTags = lexicalTags,
                DroppedArbitraryStage1Tags = droppedSemanticTags,
                ImpliedAddedTags = impliedAdded,
                CombinedTags = combinedTags,
                ActivatedClauseIds = activatedIds,
                AssembledSheetFieldIds = assembledFields,
                MissingExpectedClauseIds = missing,
                DetectedIssuePatternIds = detectedIssues,
                TriggeredStatuteRefs = triggeredStatutes,
                UnresolvedCandidateTagsForQuestionize = unresolvedQuestionTags,
                ShortCircuitBlockedByProviso = shortCircuitBlocked,
                TopExclusionMode = topExclusion?.ExclusionMode,
                TopExclusionScope = topExclusion?.ExclusionScope,
                FailureReason = failureReason
            });
        }

        return results;
    }

    private static List<(ClauseBookmarkGuide Guide, int Score, bool HasNoUnmatchedLayer3)> OrderWithScopeFairTieBreak(
        List<(ClauseBookmarkGuide Guide, int Score, bool HasNoUnmatchedLayer3)> scoredList,
        Dictionary<string, NormalizedClause> clausesById)
    {
        var result = new List<(ClauseBookmarkGuide Guide, int Score, bool HasNoUnmatchedLayer3)>(scoredList.Count);
        var tieGroups = scoredList
            .GroupBy(x => (x.Score, x.HasNoUnmatchedLayer3))
            .OrderByDescending(g => g.Key.Score)
            .ThenByDescending(g => g.Key.HasNoUnmatchedLayer3);

        foreach (var tieGroup in tieGroups)
        {
            var scopeQueues = tieGroup
                .GroupBy(x => clausesById.TryGetValue(x.Guide.ClauseId, out var c) ? c.ScopeId : string.Empty, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new Queue<(ClauseBookmarkGuide Guide, int Score, bool HasNoUnmatchedLayer3)>(
                    g.OrderBy(x => x.Guide.ClauseId, StringComparer.Ordinal)))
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
}
