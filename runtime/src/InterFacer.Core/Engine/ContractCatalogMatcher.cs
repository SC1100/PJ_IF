using System.Text.RegularExpressions;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Models;

namespace InterFacer.Core.Engine;

/// <summary>
/// 상품 카탈로그 매처 (Q4 확정 2-Tier 신뢰도 구분).
/// - Tier 1 (ExactMatch): displayName 또는 aliases 유일 일치 시 즉시 계약 확정.
/// - Tier 2 (Candidates): productTags / categoryKeywords만 일치하거나 복수 상품이 걸리면
///   DB에 상품이 1개뿐이어도 임의 확정하지 않고 확인 후보 목록을 반환합니다.
/// </summary>
public sealed class ContractCatalogMatcher : IContractCatalogMatcher
{
    public ContractMatchResult Match(string utterance, IEnumerable<ContractPolicyPackage> contracts)
    {
        ArgumentNullException.ThrowIfNull(contracts);

        if (string.IsNullOrWhiteSpace(utterance))
        {
            return new ContractMatchResult(
                ContractMatchConfidence.None,
                null,
                Array.Empty<ContractMatchCandidate>());
        }

        var compactUtterance = NormalizeCompact(utterance);
        var exactMatches = new List<(ContractPolicyPackage Contract, ContractMatchCandidate Candidate, int MatchLength)>();
        var softMatches = new List<(ContractPolicyPackage Contract, ContractMatchCandidate Candidate, int MatchLength)>();

        foreach (var contract in contracts)
        {
            var manifest = contract.Manifest;

            // Tier 1: displayName / aliases (긴 표현 우선 매칭)
            var tier1Hit = FindLongestTermMatch(
                compactUtterance,
                BuildLabeledTerms(
                    (manifest.DisplayName, ContractMatchSource.DisplayName),
                    manifest.Aliases.Select(a => (a, ContractMatchSource.Alias))));

            if (tier1Hit is not null)
            {
                var (term, source, len) = tier1Hit.Value;
                exactMatches.Add((
                    contract,
                    new ContractMatchCandidate(contract.ContractGroupId, manifest.DisplayName, term, source),
                    len));
                continue;
            }

            // Tier 2: Optional productTags / categoryKeywords (일반 보험군 키워드는 후보로만 제시)
            var tier2Hit = FindLongestTermMatch(
                compactUtterance,
                BuildLabeledTerms(
                    null,
                    manifest.ProductTags.Select(t => (t, ContractMatchSource.ProductTag))
                        .Concat(manifest.CategoryKeywords.Select(k => (k, ContractMatchSource.CategoryKeyword)))));

            if (tier2Hit is not null)
            {
                var (term, source, len) = tier2Hit.Value;
                softMatches.Add((
                    contract,
                    new ContractMatchCandidate(contract.ContractGroupId, manifest.DisplayName, term, source),
                    len));
            }
        }

        if (exactMatches.Count == 1)
        {
            var hit = exactMatches[0];
            return new ContractMatchResult(
                ContractMatchConfidence.ExactMatch,
                hit.Contract,
                new[] { hit.Candidate });
        }

        if (exactMatches.Count > 1)
        {
            var candidates = exactMatches
                .OrderByDescending(x => x.MatchLength)
                .ThenBy(x => x.Candidate.ContractGroupId, StringComparer.Ordinal)
                .Select(x => x.Candidate)
                .ToList();

            return new ContractMatchResult(ContractMatchConfidence.Candidates, null, candidates);
        }

        if (softMatches.Count > 0)
        {
            var candidates = softMatches
                .OrderByDescending(x => x.MatchLength)
                .ThenBy(x => x.Candidate.ContractGroupId, StringComparer.Ordinal)
                .Select(x => x.Candidate)
                .ToList();

            return new ContractMatchResult(ContractMatchConfidence.Candidates, null, candidates);
        }

        return new ContractMatchResult(
            ContractMatchConfidence.None,
            null,
            Array.Empty<ContractMatchCandidate>());
    }

    /// <summary>
    /// 계약 확정 시 상담 시트의 ContractContext를 초기화합니다.
    /// 단일 버전 상품(manifest.Versions.Count &lt;= 1)은 Q3 확정 규칙에 따라 즉시 Resolved로 초기화합니다.
    /// </summary>
    public static void InitializeContractContext(
        ConsultationSheet sheet,
        ContractPolicyPackage contract,
        string defaultBaseVersionStrategy = "Latest")
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(contract);

        var orderedVersions = contract.Manifest.Versions
            .Where(v => contract.VersionsById.ContainsKey(v.VersionId))
            .OrderBy(v => v.EffectiveFrom, StringComparer.Ordinal)
            .ThenBy(v => v.VersionId, StringComparer.Ordinal)
            .ToList();

        var baseVersion = string.Equals(defaultBaseVersionStrategy, "Oldest", StringComparison.OrdinalIgnoreCase)
            ? orderedVersions.FirstOrDefault()
            : orderedVersions.LastOrDefault();

        var ctx = sheet.ContractContext;
        ctx.SourceType = "StandardPolicyDb";
        ctx.ContractGroupId = contract.ContractGroupId;
        ctx.ActiveBaseVersionId = baseVersion?.VersionId ?? contract.VersionsById.Keys.FirstOrDefault();
        ctx.CandidateVersionIds = orderedVersions.Select(v => v.VersionId).ToList();
        ctx.VersionResolutionState = contract.Manifest.Versions.Count <= 1
            ? VersionResolutionState.Resolved
            : VersionResolutionState.Unresolved;

        SyncRiderStatesForVersion(sheet, contract, ctx.ActiveBaseVersionId);
    }

    /// <summary>
    /// 현재 활성 버전(ActiveBaseVersionId)에서 유효한 선택특약 스코프 목록에 맞춰 RiderStates를 동기화합니다.
    /// 세대가 전환되어 더 이상 유효하지 않은 타 세대 전용 스코프는 정리하고, 새 버전의 선택특약을 Unasked로 초기화합니다.
    /// </summary>
    public static void SyncRiderStatesForVersion(
        ConsultationSheet sheet,
        ContractPolicyPackage contract,
        string? activeVersionId)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(contract);

        var ctx = sheet.ContractContext;
        var activeScopes = contract.GetActiveScopesForVersion(activeVersionId);
        var activeOptionalScopeIds = activeScopes
            .Where(s => !s.IsMandatory)
            .Select(s => s.ScopeId)
            .ToHashSet(StringComparer.Ordinal);

        // 타 세대 전용 스코프 키 제거
        var staleKeys = ctx.RiderStates.Keys
            .Where(k => !activeOptionalScopeIds.Contains(k))
            .ToList();
        foreach (var staleKey in staleKeys)
        {
            ctx.RiderStates.Remove(staleKey);
        }

        // 현재 버전의 선택특약 스코프 초기화
        foreach (var scopeId in activeOptionalScopeIds)
        {
            if (!ctx.RiderStates.ContainsKey(scopeId))
            {
                ctx.RiderStates[scopeId] = RiderSubscriptionState.Unasked;
            }
        }
    }

    private static IEnumerable<(string Term, ContractMatchSource Source)> BuildLabeledTerms(
        (string Term, ContractMatchSource Source)? primary,
        IEnumerable<(string Term, ContractMatchSource Source)> extras)
    {
        if (primary.HasValue && !string.IsNullOrWhiteSpace(primary.Value.Term))
        {
            yield return primary.Value;
        }

        foreach (var item in extras)
        {
            if (!string.IsNullOrWhiteSpace(item.Term))
            {
                yield return item;
            }
        }
    }

    private static (string Term, ContractMatchSource Source, int CompactLength)? FindLongestTermMatch(
        string compactUtterance,
        IEnumerable<(string Term, ContractMatchSource Source)> terms)
    {
        (string Term, ContractMatchSource Source, int CompactLength)? best = null;

        foreach (var (rawTerm, source) in terms)
        {
            var compactTerm = NormalizeCompact(rawTerm);
            if (compactTerm.Length == 0)
            {
                continue;
            }

            if (compactUtterance.Contains(compactTerm, StringComparison.OrdinalIgnoreCase))
            {
                if (best is null || compactTerm.Length > best.Value.CompactLength)
                {
                    best = (rawTerm.Trim(), source, compactTerm.Length);
                }
            }
        }

        return best;
    }

    private static string NormalizeCompact(string text)
        => Regex.Replace(text.Trim(), @"\s+", string.Empty);
}
