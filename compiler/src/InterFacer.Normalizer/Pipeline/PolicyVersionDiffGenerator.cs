using InterFacer.Normalizer.Models;

namespace InterFacer.Normalizer.Pipeline;

/// <summary>
/// 다중 버전 정책 패키지용 Flat Anchor + Delta 및 개정 경계 Diff 자동 생성기 (SRP 전담 모듈).
/// - 체이닝(A->B->C) 없이 항상 단일 Anchor(A) 대비 1단계 Delta(delta_clauses.json)를 생성한다.
/// - 직전 버전 대비 변경 조항·영향 태그·경계일을 자동 산출해 metadata.json의 diffFromPrevious에 기록한다.
/// </summary>
public sealed class PolicyVersionDiffGenerator
{
    public static bool AreClausesSubstantivelyEqual(NormalizedClause a, NormalizedClause b)
    {
        return string.Equals(a.ClauseId, b.ClauseId, StringComparison.Ordinal) &&
               string.Equals(a.ScopeId, b.ScopeId, StringComparison.Ordinal) &&
               string.Equals(a.CoverageItem, b.CoverageItem, StringComparison.Ordinal) &&
               string.Equals(a.ClauseRole, b.ClauseRole, StringComparison.Ordinal) &&
               string.Equals(a.ArticleTitle, b.ArticleTitle, StringComparison.Ordinal) &&
               string.Equals(a.Breadcrumb, b.Breadcrumb, StringComparison.Ordinal) &&
               string.Equals(a.ParentLeadText ?? string.Empty, b.ParentLeadText ?? string.Empty, StringComparison.Ordinal) &&
               string.Equals(a.Text, b.Text, StringComparison.Ordinal);
    }

    public ClauseDeltaDocument BuildFlatDelta(
        string versionId,
        string baseVersionId,
        ClausesDocument anchorClauses,
        ClausesDocument currentClauses)
    {
        ArgumentNullException.ThrowIfNull(anchorClauses);
        ArgumentNullException.ThrowIfNull(currentClauses);

        var anchorMap = anchorClauses.Clauses
            .ToDictionary(c => c.ClauseId, StringComparer.Ordinal);
        var currentMap = currentClauses.Clauses
            .ToDictionary(c => c.ClauseId, StringComparer.Ordinal);

        var added = new List<NormalizedClause>();
        var modified = new List<NormalizedClause>();
        var removed = new List<string>();

        foreach (var currentClause in currentClauses.Clauses)
        {
            if (!anchorMap.TryGetValue(currentClause.ClauseId, out var anchorClause))
            {
                added.Add(currentClause);
            }
            else if (!AreClausesSubstantivelyEqual(anchorClause, currentClause))
            {
                modified.Add(currentClause);
            }
        }

        foreach (var anchorClause in anchorClauses.Clauses)
        {
            if (!currentMap.ContainsKey(anchorClause.ClauseId))
            {
                removed.Add(anchorClause.ClauseId);
            }
        }

        return new ClauseDeltaDocument
        {
            VersionId = versionId,
            BaseVersionId = baseVersionId,
            AddedClauses = added,
            ModifiedClauses = modified,
            RemovedClauseIds = removed
        };
    }

    public static ClausesDocument ApplyDelta(ClausesDocument anchorClauses, ClauseDeltaDocument delta)
    {
        ArgumentNullException.ThrowIfNull(anchorClauses);
        ArgumentNullException.ThrowIfNull(delta);

        var removedSet = new HashSet<string>(delta.RemovedClauseIds, StringComparer.Ordinal);
        var modifiedMap = delta.ModifiedClauses
            .ToDictionary(c => c.ClauseId, StringComparer.Ordinal);

        var merged = new List<NormalizedClause>(anchorClauses.Clauses.Count + delta.AddedClauses.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var baseClause in anchorClauses.Clauses)
        {
            if (removedSet.Contains(baseClause.ClauseId))
            {
                continue;
            }

            if (modifiedMap.TryGetValue(baseClause.ClauseId, out var modClause))
            {
                merged.Add(modClause);
            }
            else
            {
                merged.Add(baseClause);
            }

            seen.Add(baseClause.ClauseId);
        }

        foreach (var added in delta.AddedClauses)
        {
            if (seen.Add(added.ClauseId))
            {
                merged.Add(added);
            }
        }

        return new ClausesDocument
        {
            VersionId = delta.VersionId,
            Clauses = merged
        };
    }

    public List<VersionDiffEntry> BuildDiffFromPrevious(
        PolicyVersionEntry currentVersion,
        ClausesDocument currentClauses,
        PolicyMetadataDocument currentMeta,
        PolicyVersionEntry? previousVersion,
        ClausesDocument? previousClauses,
        PolicyMetadataDocument? previousMeta,
        IReadOnlyList<VersionDiffEntry>? explicitDiffs = null)
    {
        var results = new List<VersionDiffEntry>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        // 1) source.json에 명시된 세대 전환 / 핵심 경계 요약 우선 반영
        if (explicitDiffs is not null)
        {
            foreach (var entry in explicitDiffs)
            {
                if (string.IsNullOrWhiteSpace(entry.DiffId) || !seenIds.Add(entry.DiffId))
                {
                    continue;
                }

                results.Add(new VersionDiffEntry
                {
                    DiffId = entry.DiffId,
                    ChangedClauseIds = entry.ChangedClauseIds.Distinct(StringComparer.Ordinal).ToList(),
                    AffectedTags = entry.AffectedTags.Distinct(StringComparer.Ordinal).ToList(),
                    BoundaryDate = string.IsNullOrWhiteSpace(entry.BoundaryDate)
                        ? currentVersion.EffectiveFrom
                        : entry.BoundaryDate,
                    PreviousVersionId = string.IsNullOrWhiteSpace(entry.PreviousVersionId)
                        ? (previousVersion?.VersionId ?? currentVersion.PreviousVersionId ?? string.Empty)
                        : entry.PreviousVersionId,
                    Summary = entry.Summary
                });
            }
        }

        if (previousVersion is null || previousClauses is null)
        {
            return results;
        }

        var prevClauseMap = previousClauses.Clauses.ToDictionary(c => c.ClauseId, StringComparer.Ordinal);
        var currClauseMap = currentClauses.Clauses.ToDictionary(c => c.ClauseId, StringComparer.Ordinal);
        var prevBookmarkMap = (previousMeta?.ClauseBookmarks ?? new List<ClauseBookmarkGuide>())
            .ToDictionary(b => b.ClauseId, StringComparer.Ordinal);
        var currBookmarkMap = currentMeta.ClauseBookmarks
            .ToDictionary(b => b.ClauseId, StringComparer.Ordinal);

        var isGenerationChange =
            (!string.IsNullOrWhiteSpace(currentVersion.GenerationLabel) &&
             !string.IsNullOrWhiteSpace(previousVersion.GenerationLabel) &&
             !string.Equals(currentVersion.GenerationLabel, previousVersion.GenerationLabel, StringComparison.OrdinalIgnoreCase)) ||
            !currentVersion.ScopeIds.OrderBy(s => s, StringComparer.Ordinal)
                .SequenceEqual(previousVersion.ScopeIds.OrderBy(s => s, StringComparer.Ordinal), StringComparer.Ordinal);

        if (isGenerationChange)
        {
            var genDiffId = $"diff_{previousVersion.VersionId}_to_{currentVersion.VersionId}_generation";
            if (seenIds.Add(genDiffId))
            {
                var changedIds = new List<string>();
                var affectedTags = new HashSet<string>(StringComparer.Ordinal);

                foreach (var c in currentClauses.Clauses)
                {
                    if (!prevClauseMap.TryGetValue(c.ClauseId, out var prev) || !AreClausesSubstantivelyEqual(prev, c))
                    {
                        changedIds.Add(c.ClauseId);
                        CollectFocusedTags(currBookmarkMap, c.ClauseId, affectedTags);
                    }
                }

                foreach (var prev in previousClauses.Clauses)
                {
                    if (!currClauseMap.ContainsKey(prev.ClauseId))
                    {
                        changedIds.Add(prev.ClauseId);
                        CollectFocusedTags(prevBookmarkMap, prev.ClauseId, affectedTags);
                    }
                }

                var prevGen = string.IsNullOrWhiteSpace(previousVersion.GenerationLabel)
                    ? previousVersion.VersionId
                    : previousVersion.GenerationLabel;
                var currGen = string.IsNullOrWhiteSpace(currentVersion.GenerationLabel)
                    ? currentVersion.VersionId
                    : currentVersion.GenerationLabel;

                results.Add(new VersionDiffEntry
                {
                    DiffId = genDiffId,
                    ChangedClauseIds = changedIds.Distinct(StringComparer.Ordinal).ToList(),
                    AffectedTags = affectedTags.OrderBy(t => t, StringComparer.Ordinal).ToList(),
                    BoundaryDate = currentVersion.EffectiveFrom,
                    PreviousVersionId = previousVersion.VersionId,
                    Summary = $"{currentVersion.EffectiveFrom} 기준 세대/약관 구조 변경 ({prevGen} -> {currGen}): 스코프 및 보장·면책 체계 개정 (변경 조항 {changedIds.Count}건)"
                });
            }

            return results;
        }

        // 2) 동세대 개정: 조문(ScopeId + ArticleTitle) 단위로 추가/수정/삭제 조항 그룹화하여 정밀 Diff 생성
        var changedGroups = new Dictionary<string, (string ScopeId, string ArticleTitle, List<string> ClauseIds, HashSet<string> Tags, int Added, int Modified, int Removed)>(StringComparer.Ordinal);

        void AddToGroup(string scopeId, string articleTitle, string clauseId, string changeKind, Dictionary<string, ClauseBookmarkGuide> bmMap)
        {
            var key = $"{scopeId}::{articleTitle}";
            if (!changedGroups.TryGetValue(key, out var g))
            {
                g = (scopeId, articleTitle, new List<string>(), new HashSet<string>(StringComparer.Ordinal), 0, 0, 0);
            }

            if (!g.ClauseIds.Contains(clauseId, StringComparer.Ordinal))
            {
                g.ClauseIds.Add(clauseId);
            }

            CollectFocusedTags(bmMap, clauseId, g.Tags);
            g = changeKind switch
            {
                "added" => g with { Added = g.Added + 1 },
                "modified" => g with { Modified = g.Modified + 1 },
                _ => g with { Removed = g.Removed + 1 }
            };
            changedGroups[key] = g;
        }

        foreach (var curr in currentClauses.Clauses)
        {
            if (!prevClauseMap.TryGetValue(curr.ClauseId, out var prev))
            {
                AddToGroup(curr.ScopeId, curr.ArticleTitle, curr.ClauseId, "added", currBookmarkMap);
            }
            else if (!AreClausesSubstantivelyEqual(prev, curr))
            {
                AddToGroup(curr.ScopeId, curr.ArticleTitle, curr.ClauseId, "modified", currBookmarkMap);
                CollectFocusedTags(prevBookmarkMap, curr.ClauseId, changedGroups[$"{curr.ScopeId}::{curr.ArticleTitle}"].Tags);
            }
        }

        foreach (var prev in previousClauses.Clauses)
        {
            if (!currClauseMap.ContainsKey(prev.ClauseId))
            {
                AddToGroup(prev.ScopeId, prev.ArticleTitle, prev.ClauseId, "removed", prevBookmarkMap);
            }
        }

        var idx = 0;
        foreach (var (_, group) in changedGroups.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            idx++;
            var diffId = $"diff_{previousVersion.VersionId}_to_{currentVersion.VersionId}_{idx:D2}";
            if (!seenIds.Add(diffId))
            {
                continue;
            }

            var detailParts = new List<string>();
            if (group.Added > 0) detailParts.Add($"신설 {group.Added}건");
            if (group.Modified > 0) detailParts.Add($"개정 {group.Modified}건");
            if (group.Removed > 0) detailParts.Add($"삭제 {group.Removed}건");

            results.Add(new VersionDiffEntry
            {
                DiffId = diffId,
                ChangedClauseIds = group.ClauseIds,
                AffectedTags = group.Tags.OrderBy(t => t, StringComparer.Ordinal).ToList(),
                BoundaryDate = currentVersion.EffectiveFrom,
                PreviousVersionId = previousVersion.VersionId,
                Summary = $"{currentVersion.EffectiveFrom} 개정 ({previousVersion.VersionId} -> {currentVersion.VersionId}) [{group.ScopeId}] {group.ArticleTitle}: {string.Join(", ", detailParts)}"
            });
        }

        return results;
    }

    private static void CollectFocusedTags(
        Dictionary<string, ClauseBookmarkGuide> bookmarkMap,
        string clauseId,
        HashSet<string> target)
    {
        if (!bookmarkMap.TryGetValue(clauseId, out var bm))
        {
            return;
        }

        // 과도한 광역 경계 경보(모든 상담에 걸리는 Layer 1 광역 태그)를 피하고 세부 Layer 3/Layer 2 태그 우선 수집
        var focused = bm.TagLayers.Layer3.Concat(bm.TagLayers.Layer2).ToList();
        if (focused.Count == 0)
        {
            focused = bm.TagLayers.Layer1.ToList();
        }

        foreach (var tag in focused)
        {
            if (!string.IsNullOrWhiteSpace(tag))
            {
                target.Add(tag);
            }
        }
    }
}
