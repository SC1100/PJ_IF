using InterFacer.Core.Models;

namespace InterFacer.Core.Engine;

/// <summary>
/// 다중 판매기간·세대 상품에서 가입시기 미확인(Ambiguous) 시 현재 기준 버전의 조항과
/// 이전 판매기간·세대 버전의 상이 조항을 결정론적으로 대조하는 전용 비교기 (SRP).
/// 1) SameClauseId: 타 버전에 동일 ClauseId가 존재하고 원문이 변경된 조항 직접 매칭
/// 2) CrossScopeTagMatch: 세대 교체로 ScopeIds·ClauseId 체계가 변경된 경우,
///    동일 Layer 3 세부 태그를 공유하며 실질 보장/면책 역할이 반전·변경된 대응 조항 자동 매칭
/// </summary>
public static class CrossVersionClauseComparer
{
    public const string MatchKindSameClauseId = "SameClauseId";
    public const string MatchKindCrossScopeTag = "CrossScopeTagMatch";

    private static readonly HashSet<string> SubstantiveClauseRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Coverage",
        "Exclusion",
        "Limit"
    };

    private static readonly HashSet<string> CrossScopeTargetRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Coverage",
        "Exclusion"
    };

    public sealed class CrossVersionClauseComparison
    {
        public required string MatchKind { get; init; }
        public required int Priority { get; init; }
        public required int SourceScore { get; init; }
        public required NormalizedClause CurrentClause { get; init; }
        public required ClauseBookmarkGuide CurrentBookmark { get; init; }
        public required PolicyVersionEntry CurrentVersionInfo { get; init; }
        public required PolicyVersionEntry OtherVersionInfo { get; init; }
        public required NormalizedClause OtherClause { get; init; }
        public required string OtherExclusionMode { get; init; }
        public IReadOnlyList<string> MatchedLayer3Tags { get; init; } = Array.Empty<string>();
    }

    /// <summary>
    /// 현재 활성 조항 목록(Stage 2 프롬프트용)에 대해 이전 판매기간·세대 대비 상이 조항을 탐색합니다.
    /// </summary>
    public static IReadOnlyList<CrossVersionClauseComparison> FindComparisonsForActiveClauses(
        ContractPolicyPackage contract,
        PolicyVersionPackage currentVersion,
        IReadOnlyList<ActiveClauseContext> activeClauses,
        IReadOnlySet<string>? activatedTags = null,
        int maxResults = 8)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(currentVersion);
        ArgumentNullException.ThrowIfNull(activeClauses);

        var candidates = activeClauses
            .Select(ac => (ac.Clause, ac.Bookmark, Score: ac.ActivationScore))
            .ToList();

        return FindComparisonsCore(contract, currentVersion, candidates, activatedTags, maxResults);
    }

    /// <summary>
    /// 최종 브리핑에 실제 인용된 조항 목록(ResponseGuardrail 원문 병기용)에 대해 이전 버전 상이 조항을 탐색합니다.
    /// </summary>
    public static IReadOnlyList<CrossVersionClauseComparison> FindComparisonsForCitedClauses(
        ContractPolicyPackage contract,
        PolicyVersionPackage currentVersion,
        IReadOnlyList<string> citedClauseIds,
        IReadOnlySet<string>? activatedTags = null,
        int maxResults = 6)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(currentVersion);
        ArgumentNullException.ThrowIfNull(citedClauseIds);

        var candidates = new List<(NormalizedClause Clause, ClauseBookmarkGuide Bookmark, int Score)>();
        var score = citedClauseIds.Count * 10;
        foreach (var cid in citedClauseIds)
        {
            if (!currentVersion.ClausesById.TryGetValue(cid, out var clause))
            {
                continue;
            }

            currentVersion.BookmarksById.TryGetValue(cid, out var bookmark);
            candidates.Add((clause, bookmark ?? new ClauseBookmarkGuide { ClauseId = cid }, score));
            score -= 10;
        }

        return FindComparisonsCore(contract, currentVersion, candidates, activatedTags, maxResults);
    }

    private static IReadOnlyList<CrossVersionClauseComparison> FindComparisonsCore(
        ContractPolicyPackage contract,
        PolicyVersionPackage currentVersion,
        IReadOnlyList<(NormalizedClause Clause, ClauseBookmarkGuide Bookmark, int Score)> candidates,
        IReadOnlySet<string>? activatedTags,
        int maxResults)
    {
        var currentVerId = currentVersion.VersionInfo.VersionId;
        var otherVersions = contract.Manifest.Versions
            .Where(v => !string.Equals(v.VersionId, currentVerId, StringComparison.Ordinal) &&
                        contract.VersionsById.ContainsKey(v.VersionId))
            .OrderByDescending(v => v.EffectiveFrom, StringComparer.Ordinal)
            .ToList();

        if (otherVersions.Count == 0 || candidates.Count == 0)
        {
            return Array.Empty<CrossVersionClauseComparison>();
        }

        var currentScopeSet = contract.GetActiveScopeIdsForVersion(currentVerId);
        var results = new List<CrossVersionClauseComparison>();
        var seenOtherTargets = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (currentClause, currentBookmark, sourceScore) in candidates)
        {
            CrossVersionClauseComparison? bestMatch = null;

            foreach (var otherVer in otherVersions)
            {
                var otherPkg = contract.VersionsById[otherVer.VersionId];

                // 1차: 동일 ClauseId 직접 매칭 (원문 텍스트가 실제로 달라진 경우)
                if (otherPkg.ClausesById.TryGetValue(currentClause.ClauseId, out var sameIdClause))
                {
                    if (!string.Equals(sameIdClause.Text, currentClause.Text, StringComparison.Ordinal))
                    {
                        otherPkg.BookmarksById.TryGetValue(currentClause.ClauseId, out var otherBm);
                        var otherExclMode = otherBm?.ExclusionMode ?? ExclusionModes.None;
                        var exclModeChanged = !string.Equals(currentBookmark.ExclusionMode, otherExclMode, StringComparison.OrdinalIgnoreCase);
                        var isExclusion = string.Equals(currentClause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase);

                        bestMatch = new CrossVersionClauseComparison
                        {
                            MatchKind = MatchKindSameClauseId,
                            Priority = exclModeChanged ? 0 : (isExclusion ? 1 : 2),
                            SourceScore = sourceScore,
                            CurrentClause = currentClause,
                            CurrentBookmark = currentBookmark,
                            CurrentVersionInfo = currentVersion.VersionInfo,
                            OtherVersionInfo = otherVer,
                            OtherClause = sameIdClause,
                            OtherExclusionMode = otherExclMode
                        };
                        break;
                    }

                    continue;
                }

                // 2차: 세대 교체로 ScopeIds·ClauseId 체계가 달라진 경우, Layer 3 세부 태그 기반 대응 조항 매칭
                if (!SubstantiveClauseRoles.Contains(currentClause.ClauseRole) ||
                    currentBookmark.TagLayers.Layer3.Count == 0)
                {
                    continue;
                }

                var otherScopeSet = contract.GetActiveScopeIdsForVersion(otherVer.VersionId);
                if (currentScopeSet.SetEquals(otherScopeSet))
                {
                    continue;
                }

                var crossMatch = TryFindCrossScopeMatch(
                    currentVersion,
                    currentClause,
                    currentBookmark,
                    sourceScore,
                    otherPkg,
                    currentScopeSet,
                    activatedTags);

                if (crossMatch is not null)
                {
                    bestMatch = crossMatch;
                    break;
                }
            }

            if (bestMatch is null)
            {
                continue;
            }

            var dedupKey = $"{bestMatch.OtherVersionInfo.VersionId}::{bestMatch.OtherClause.ClauseId}";
            if (seenOtherTargets.Add(dedupKey))
            {
                results.Add(bestMatch);
            }
        }

        return results
            .OrderBy(r => r.Priority)
            .ThenByDescending(r => r.SourceScore)
            .Take(Math.Max(1, maxResults))
            .ToList();
    }

    private static CrossVersionClauseComparison? TryFindCrossScopeMatch(
        PolicyVersionPackage currentVersion,
        NormalizedClause currentClause,
        ClauseBookmarkGuide currentBookmark,
        int sourceScore,
        PolicyVersionPackage otherPkg,
        IReadOnlySet<string> currentScopeSet,
        IReadOnlySet<string>? activatedTags)
    {
        var sourceL3 = activatedTags is { Count: > 0 }
            ? currentBookmark.TagLayers.Layer3.Where(activatedTags.Contains).ToHashSet(StringComparer.Ordinal)
            : currentBookmark.TagLayers.Layer3.ToHashSet(StringComparer.Ordinal);

        if (sourceL3.Count == 0)
        {
            return null;
        }

        var sourceL1 = currentBookmark.TagLayers.Layer1.ToHashSet(StringComparer.Ordinal);
        var sourceL2 = currentBookmark.TagLayers.Layer2.ToHashSet(StringComparer.Ordinal);
        var currentIsExclusion = string.Equals(currentClause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase);
        var currentIsCoverage = string.Equals(currentClause.ClauseRole, "Coverage", StringComparison.OrdinalIgnoreCase);

        CrossVersionClauseComparison? best = null;
        var bestScore = int.MinValue;
        var bestOrder = int.MaxValue;

        var clausesList = otherPkg.ClausesDocument.Clauses;
        for (var idx = 0; idx < clausesList.Count; idx++)
        {
            var otherClause = clausesList[idx];
            if (!CrossScopeTargetRoles.Contains(otherClause.ClauseRole))
            {
                continue;
            }

            // 세대 교체로 신설·대체된 스코프(또는 현재 버전에 없는 ClauseId)에 속한 조항만 대상
            if (currentScopeSet.Contains(otherClause.ScopeId) &&
                currentVersion.ClausesById.ContainsKey(otherClause.ClauseId))
            {
                continue;
            }

            if (!otherPkg.BookmarksById.TryGetValue(otherClause.ClauseId, out var otherBm) ||
                otherBm.TagLayers.Layer3.Count == 0)
            {
                continue;
            }

            var sharedL3 = otherBm.TagLayers.Layer3
                .Where(sourceL3.Contains)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (sharedL3.Count == 0)
            {
                continue;
            }

            var otherIsExclusion = string.Equals(otherClause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase);
            var otherIsCoverage = string.Equals(otherClause.ClauseRole, "Coverage", StringComparison.OrdinalIgnoreCase);
            var roleFlipped = (currentIsExclusion && otherIsCoverage) || (currentIsCoverage && otherIsExclusion);
            var exclModeChanged = !string.Equals(currentBookmark.ExclusionMode, otherBm.ExclusionMode, StringComparison.OrdinalIgnoreCase);

            // 역할 반전이나 면책 모드 변화가 없고 본문까지 동일하면 스킵
            if (!roleFlipped && !exclModeChanged &&
                string.Equals(otherClause.Text, currentClause.Text, StringComparison.Ordinal))
            {
                continue;
            }

            var sharedL2Count = otherBm.TagLayers.Layer2.Count(sourceL2.Contains);
            var sharedL1Count = otherBm.TagLayers.Layer1.Count(sourceL1.Contains);

            var matchScore =
                (roleFlipped ? 100 : 0) +
                (exclModeChanged ? 40 : 0) +
                (sharedL3.Count * 20) +
                (sharedL2Count * 5) +
                (sharedL1Count * 3);

            if (matchScore > bestScore || (matchScore == bestScore && idx < bestOrder))
            {
                bestScore = matchScore;
                bestOrder = idx;
                best = new CrossVersionClauseComparison
                {
                    MatchKind = MatchKindCrossScopeTag,
                    Priority = (roleFlipped || exclModeChanged) ? 0 : 1,
                    SourceScore = sourceScore,
                    CurrentClause = currentClause,
                    CurrentBookmark = currentBookmark,
                    CurrentVersionInfo = currentVersion.VersionInfo,
                    OtherVersionInfo = otherPkg.VersionInfo,
                    OtherClause = otherClause,
                    OtherExclusionMode = otherBm.ExclusionMode,
                    MatchedLayer3Tags = sharedL3
                };
            }
        }

        return best;
    }
}
