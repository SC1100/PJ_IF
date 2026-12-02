using InterFacer.Core.Models;
using InterFacer.Core.Options;

namespace InterFacer.Core.Engine;

/// <summary>
/// 가입시기(개정 Diff) 및 선택특약(Rider) 지연 확인(Lazy Resolution) 스캐너 (Q3 확정 규격 준수).
/// - ConsultationSheet.Fields에 가상 시스템 필드를 섞지 않고 ContractContext와 스캔 결과(TurnDirective)로 전담 관리합니다.
/// - 단일 버전 상품(Versions.Count &lt;= 1)은 가입시기를 묻지 않습니다.
/// - 선택특약은 단순 Definition이 아닌 실질 판별 조항(Coverage/Exclusion/Limit)이 ON 되었을 때만 확인을 요청합니다.
/// </summary>
public sealed class VersionAndRiderScanner
{
    private static readonly HashSet<string> SubstantiveClauseRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Coverage",
        "Exclusion",
        "Limit"
    };

    public VersionAndRiderScanResult Scan(
        ContractPolicyPackage contract,
        ConsultationSheet sheet,
        IReadOnlyList<ActiveClauseContext> activeClauses,
        EngineSettings engineSettings)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(activeClauses);
        ArgumentNullException.ThrowIfNull(engineSettings);

        var matchedDiffs = new List<VersionDiffEntry>();
        var pendingBoundaryDates = new List<string>();
        var requireVersionResolution = false;

        // 1) 가입시기(Diff) 지연 확인 스캔
        if (engineSettings.EnableLazyVersionResolution &&
            contract.Manifest.Versions.Count > 1 &&
            sheet.ContractContext.VersionResolutionState == VersionResolutionState.Unresolved)
        {
            var seenDiffIds = new HashSet<string>(StringComparer.Ordinal);
            var activeClauseIds = activeClauses.Select(c => c.Clause.ClauseId).ToList();

            foreach (var tag in sheet.ActivatedTags)
            {
                if (contract.VersionDiffIndex.DiffsByTag.TryGetValue(tag, out var diffs))
                {
                    foreach (var diff in diffs)
                    {
                        if (seenDiffIds.Add(diff.DiffId))
                        {
                            matchedDiffs.Add(diff);
                        }
                    }
                }
            }

            foreach (var clauseId in activeClauseIds)
            {
                if (contract.VersionDiffIndex.DiffsByClauseId.TryGetValue(clauseId, out var diffs))
                {
                    foreach (var diff in diffs)
                    {
                        if (seenDiffIds.Add(diff.DiffId))
                        {
                            matchedDiffs.Add(diff);
                        }
                    }
                }
            }

            if (matchedDiffs.Count > 0)
            {
                requireVersionResolution = true;
                pendingBoundaryDates = matchedDiffs
                    .Select(d => d.BoundaryDate)
                    .Where(d => !string.IsNullOrWhiteSpace(d))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(d => d, StringComparer.Ordinal)
                    .ToList();
            }
        }

        // 2) 선택특약(Rider) 지연 확인 스캔 (실질 판별 조항만 트리거 + 전제조건 일시 보류 스코프 제외)
        var pendingRiderScopeIds = new List<string>();
        if (engineSettings.EnableLazyRiderResolution)
        {
            var suppressedScopes = ScopePrerequisiteEvaluator.GetTemporarilySuppressedScopes(contract, sheet);

            foreach (var activeClause in activeClauses)
            {
                if (!SubstantiveClauseRoles.Contains(activeClause.Clause.ClauseRole))
                {
                    continue;
                }

                var scopeId = activeClause.Clause.ScopeId;
                if (!contract.ScopesById.TryGetValue(scopeId, out var scopeDef) ||
                    scopeDef.IsMandatory ||
                    suppressedScopes.Contains(scopeId))
                {
                    continue;
                }

                if (!sheet.ContractContext.RiderStates.TryGetValue(scopeId, out var riderState))
                {
                    riderState = RiderSubscriptionState.Unasked;
                    sheet.ContractContext.RiderStates[scopeId] = riderState;
                }

                if (riderState == RiderSubscriptionState.Unasked &&
                    !pendingRiderScopeIds.Contains(scopeId, StringComparer.Ordinal))
                {
                    pendingRiderScopeIds.Add(scopeId);
                }
            }
        }

        return new VersionAndRiderScanResult
        {
            RequireVersionResolution = requireVersionResolution,
            PendingBoundaryDates = pendingBoundaryDates,
            MatchedDiffs = matchedDiffs,
            RequireRiderResolution = pendingRiderScopeIds.Count > 0,
            PendingRiderScopeIds = pendingRiderScopeIds
        };
    }
}
