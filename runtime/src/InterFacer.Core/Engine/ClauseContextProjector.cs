using System.Text.RegularExpressions;
using InterFacer.Core.Models;

namespace InterFacer.Core.Engine;

/// <summary>
/// 약관 원문(Authoritative Source)과 탐색·질문 턴 내부 참조 뷰(Exploration Index)를 물리적으로 분리하는 전용 투영기(SRP).
/// - 탐색·질문 턴(AskQuestion / ResolveConflict): 질문·단서·면책 판별에 직접 필요한 FocusClauses만 원문 전문을 제공하고,
///   나머지 활성 조항은 경량 목차(OutlineIndex)로 압축하여 탐색 턴 토큰과 노이즈를 대폭 절감합니다.
/// - 최종 브리핑 턴(FinalBriefing): DB 무변형 원문 전문을 역할별 3개 물리 섹션
///   (보장·정의·한도 / 보상 제외·예외 단서 / 계약 특칙·절차)으로 분리해 LLM 주의력 분산과 조항 매몰을 방지합니다.
/// </summary>
public static class ClauseContextProjector
{
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    public sealed record ExplorationClauseOutline(
        string ClauseId,
        string ScopeId,
        string ClauseRole,
        string CoverageItem,
        string ArticleTitle,
        string Breadcrumb,
        string ExclusionMode,
        string ExclusionScope,
        string BriefPreview);

    public sealed record ExplorationClauseProjection(
        IReadOnlyList<ActiveClauseContext> FocusClauses,
        IReadOnlyList<ExplorationClauseOutline> OutlineIndex);

    public sealed record FinalBriefingClauseProjection(
        IReadOnlyList<ActiveClauseContext> CoverageAndLimitClauses,
        IReadOnlyList<ActiveClauseContext> ExclusionClauses,
        IReadOnlyList<ActiveClauseContext> ProcedureAndSpecialClauses);

    public static ExplorationClauseProjection BuildExplorationProjection(
        ConsultationSheet sheet,
        TurnDirective directive,
        IReadOnlyCollection<string> editableFieldIds,
        int previewChars = 100)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(directive);

        var clampedPreview = Math.Clamp(previewChars, 40, 240);
        var editableSet = editableFieldIds is not null
            ? new HashSet<string>(editableFieldIds, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        var requestedSet = new HashSet<string>(sheet.RequestedClauseIds ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        var shortCircuitSet = new HashSet<string>(directive.ShortCircuitClauseIds ?? Enumerable.Empty<string>(), StringComparer.Ordinal);

        // 1) 현재 열린 Pending/Conflict/proviso::* 및 이미 면책이 마킹된 시트 항목의 연결 조항 수집
        var provisoAndActivePendingClauseIds = new HashSet<string>(StringComparer.Ordinal);
        var triggeredExclusionClauseIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var field in sheet.Fields)
        {
            if (field.TriggeredExclusionClauseIds is { Count: > 0 })
            {
                foreach (var cid in field.TriggeredExclusionClauseIds)
                {
                    triggeredExclusionClauseIds.Add(cid);
                }
            }

            var isProviso = SheetComposer.IsProvisoFieldId(field.FieldId);
            var isOpenOrEditable = field.Status == SheetFieldStatus.Pending ||
                                   field.Status == SheetFieldStatus.Conflict ||
                                   isProviso ||
                                   editableSet.Contains(field.FieldId);

            if (isOpenOrEditable && field.SourceClauseIds is { Count: > 0 })
            {
                foreach (var cid in field.SourceClauseIds)
                {
                    provisoAndActivePendingClauseIds.Add(cid);
                }
            }
        }

        var focusClauses = new List<ActiveClauseContext>();
        var outlineIndex = new List<ExplorationClauseOutline>();

        foreach (var active in directive.ActiveClauses)
        {
            var clause = active.Clause;
            var bm = active.Bookmark;
            var isExclusion = string.Equals(clause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase);
            var isLayer3DirectExclusion = isExclusion && bm.TagLayers.Layer3.Count > 0 && active.HasNoUnmatchedLayer3;
            var isEditableLinkedExclusion = isExclusion && provisoAndActivePendingClauseIds.Contains(clause.ClauseId);
            var isShortProvisoOrExplicitRequest =
                requestedSet.Contains(clause.ClauseId) ||
                shortCircuitSet.Contains(clause.ClauseId) ||
                triggeredExclusionClauseIds.Contains(clause.ClauseId) ||
                sheet.Fields.Any(f => SheetComposer.IsProvisoFieldId(f.FieldId) &&
                                      f.SourceClauseIds.Contains(clause.ClauseId, StringComparer.Ordinal));

            // 탐색·질문 턴 전문 유지 기준:
            // - 면책·예외 판별에 직접 관여하는 Exclusion(Layer3 직접 점화 또는 열린/편집대상 시트 연결)
            // - proviso::* 단서 확인 대상, 이미 마킹된 면책, 단락 결격 조항, 명시 요청(RequestedClauseIds) 조항
            // - 반면 장문의 Definition/Coverage/Limit/Procedure는 경량 목차로 압축하여 토큰 50~70% 절감
            var includeFullText = isShortProvisoOrExplicitRequest ||
                                  isLayer3DirectExclusion ||
                                  isEditableLinkedExclusion;

            if (includeFullText)
            {
                focusClauses.Add(active);
            }
            else
            {
                outlineIndex.Add(new ExplorationClauseOutline(
                    ClauseId: clause.ClauseId,
                    ScopeId: clause.ScopeId,
                    ClauseRole: clause.ClauseRole,
                    CoverageItem: clause.CoverageItem,
                    ArticleTitle: clause.ArticleTitle,
                    Breadcrumb: clause.Breadcrumb,
                    ExclusionMode: bm.ExclusionMode,
                    ExclusionScope: bm.EffectiveExclusionScope,
                    BriefPreview: BuildBriefPreview(clause, clampedPreview)));
            }
        }

        return new ExplorationClauseProjection(focusClauses, outlineIndex);
    }

    public static FinalBriefingClauseProjection BuildFinalBriefingProjection(TurnDirective directive)
    {
        ArgumentNullException.ThrowIfNull(directive);

        var coverageAndLimit = new List<ActiveClauseContext>();
        var exclusions = new List<ActiveClauseContext>();
        var procedureAndSpecial = new List<ActiveClauseContext>();

        foreach (var active in directive.ActiveClauses)
        {
            switch (ClauseActivationEngine.GetSlotBucket(active.Clause.ClauseRole))
            {
                case ClauseActivationEngine.ClauseSlotBucket.CoverageAndLimit:
                    coverageAndLimit.Add(active);
                    break;
                case ClauseActivationEngine.ClauseSlotBucket.Exclusion:
                    exclusions.Add(active);
                    break;
                default:
                    procedureAndSpecial.Add(active);
                    break;
            }
        }

        return new FinalBriefingClauseProjection(coverageAndLimit, exclusions, procedureAndSpecial);
    }

    public static string BuildBriefPreview(NormalizedClause clause, int maxChars)
    {
        var raw = clause?.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var normalized = WhitespaceRegex.Replace(raw.Trim(), " ");
        if (normalized.Length <= maxChars)
        {
            return normalized;
        }

        return normalized[..maxChars].TrimEnd() + "…";
    }
}
