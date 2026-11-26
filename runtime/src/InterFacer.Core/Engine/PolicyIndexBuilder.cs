using InterFacer.Core.Models;

namespace InterFacer.Core.Engine;

/// <summary>
/// 상품 패키지 내 전 버전의 metadata.json에 기록된 diffFromPrevious 목록을 통합하여
/// 태그 및 조항 ID 기준으로 즉시 스캔 가능한 메모리 인덱스(VersionDiffIndex)를 구축합니다.
/// </summary>
public static class PolicyIndexBuilder
{
    public static VersionDiffIndex BuildVersionDiffIndex(IEnumerable<PolicyVersionPackage> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);

        var allDiffs = new List<VersionDiffEntry>();
        var diffsByTag = new Dictionary<string, List<VersionDiffEntry>>(StringComparer.Ordinal);
        var diffsByClauseId = new Dictionary<string, List<VersionDiffEntry>>(StringComparer.Ordinal);

        foreach (var version in versions)
        {
            var diffs = version.MetadataDocument.DiffFromPrevious;
            if (diffs is null || diffs.Count == 0)
            {
                continue;
            }

            foreach (var diff in diffs)
            {
                if (diff is null)
                {
                    continue;
                }

                allDiffs.Add(diff);

                foreach (var tag in diff.AffectedTags.Distinct(StringComparer.Ordinal))
                {
                    if (string.IsNullOrWhiteSpace(tag))
                    {
                        continue;
                    }

                    if (!diffsByTag.TryGetValue(tag, out var list))
                    {
                        list = new List<VersionDiffEntry>();
                        diffsByTag[tag] = list;
                    }

                    list.Add(diff);
                }

                foreach (var clauseId in diff.ChangedClauseIds.Distinct(StringComparer.Ordinal))
                {
                    if (string.IsNullOrWhiteSpace(clauseId))
                    {
                        continue;
                    }

                    if (!diffsByClauseId.TryGetValue(clauseId, out var list))
                    {
                        list = new List<VersionDiffEntry>();
                        diffsByClauseId[clauseId] = list;
                    }

                    list.Add(diff);
                }
            }
        }

        return new VersionDiffIndex
        {
            AllDiffs = allDiffs,
            DiffsByTag = diffsByTag.ToDictionary(
                kvp => kvp.Key,
                kvp => (IReadOnlyList<VersionDiffEntry>)kvp.Value,
                StringComparer.Ordinal),
            DiffsByClauseId = diffsByClauseId.ToDictionary(
                kvp => kvp.Key,
                kvp => (IReadOnlyList<VersionDiffEntry>)kvp.Value,
                StringComparer.Ordinal)
        };
    }
}
