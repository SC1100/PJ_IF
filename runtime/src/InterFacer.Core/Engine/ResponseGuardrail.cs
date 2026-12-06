using System.Text;
using System.Text.RegularExpressions;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Models;
using InterFacer.Core.Options;

namespace InterFacer.Core.Engine;

/// <summary>
/// Stage 2 출력 후검증 가드레일.
/// 1) citedClauseIds가 실제 이번 턴 ON 조항 및 DB clauses.json 내에 실존하는지 검증 (환각 ID 차단)
/// 2) LLM 출력 내 LaTeX 수식 기호($\rightarrow$, \times 등) 및 JSON \r 깨짐을 결정론적 유니코드로 정제
/// 3) FinalBriefing 시 LLM 생성 텍스트에 DB 무변형 원문 스트링 + 이어하기 안내 + 외부 disclaimer.txt를
///    C# 코드 레벨에서 비파괴 결합 (세션 저장본에는 ID만 저장해 이어하기 시 토큰 비대화 방지)
/// </summary>
public sealed class ResponseGuardrail
{
    private static readonly Regex LatexRightArrowRegex = new(@"\$?\s*(?:\\rightarrow|\\Rightarrow|\\to|\rightarrow|\r?ightarrow)\s*\$?", RegexOptions.Compiled);
    private static readonly Regex LatexLeftArrowRegex = new(@"\$?\s*(?:\\leftarrow|\\Leftarrow)\s*\$?", RegexOptions.Compiled);
    private static readonly Regex LatexLeftRightArrowRegex = new(@"\$?\s*(?:\\leftrightarrow|\\Leftrightarrow)\s*\$?", RegexOptions.Compiled);
    private static readonly Regex LatexTimesRegex = new(@"\$?\s*\\times\s*\$?", RegexOptions.Compiled);
    private static readonly Regex LatexLeRegex = new(@"\$?\s*\\leq?\b\s*\$?", RegexOptions.Compiled);
    private static readonly Regex LatexGeRegex = new(@"\$?\s*\\geq?\b\s*\$?", RegexOptions.Compiled);
    private static readonly Regex LatexPercentRegex = new(@"\$?\s*\\?%\s*\$", RegexOptions.Compiled);
    private static readonly Regex LatexDollarPercentRegex = new(@"\$\s*(\d+(?:\.\d+)?)\s*\\%\s*\$", RegexOptions.Compiled);
    private static readonly Regex StrayCarriageReturnRegex = new(@"\r(?!\n)", RegexOptions.Compiled);
    private static readonly Regex MultiSpaceBeforeArrowRegex = new(@"[ \t]+(→|←|↔)[ \t]+", RegexOptions.Compiled);
    private readonly IPromptProvider _promptProvider;
    private readonly InterFacerSettings _settings;

    public ResponseGuardrail(IPromptProvider promptProvider, InterFacerSettings settings)
    {
        _promptProvider = promptProvider ?? throw new ArgumentNullException(nameof(promptProvider));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public GuardrailRenderResult Apply(
        Stage2ReasonerResponseDto stage2Response,
        TurnDirective directive,
        PolicyVersionPackage version,
        bool isFinalBriefing)
    {
        ArgumentNullException.ThrowIfNull(stage2Response);
        ArgumentNullException.ThrowIfNull(directive);
        ArgumentNullException.ThrowIfNull(version);

        var activeClauseIds = directive.ActiveClauses
            .Select(c => c.Clause.ClauseId)
            .ToHashSet(StringComparer.Ordinal);

        var validatedIds = new List<string>();
        var droppedIds = new List<string>();

        foreach (var rawId in stage2Response.CitedClauseIds ?? Enumerable.Empty<string>())
        {
            var trimmed = rawId?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                continue;
            }

            if (activeClauseIds.Contains(trimmed) && version.ClausesById.ContainsKey(trimmed))
            {
                if (!validatedIds.Contains(trimmed, StringComparer.Ordinal))
                {
                    validatedIds.Add(trimmed);
                }
            }
            else if (!droppedIds.Contains(trimmed, StringComparer.Ordinal))
            {
                droppedIds.Add(trimmed);
            }
        }

        var body = SanitizeLatexArtifacts((stage2Response.ResponseMessage ?? string.Empty).Trim());

        if (!isFinalBriefing)
        {
            return new GuardrailRenderResult
            {
                DisplayMessage = body,
                StoredMessage = body,
                ValidatedCitedClauseIds = validatedIds,
                DroppedHallucinatedClauseIds = droppedIds
            };
        }

        // FinalBriefing인데 LLM이 citedClauseIds를 누락했다면 결격 조항 또는 핵심 활성 조항을 안전 폴백으로 결합
        if (validatedIds.Count == 0)
        {
            var fallbackIds = directive.ShortCircuitClauseIds.Count > 0
                ? directive.ShortCircuitClauseIds
                : directive.ActiveClauses
                    .Where(c => string.Equals(c.Clause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(c.Clause.ClauseRole, "Coverage", StringComparison.OrdinalIgnoreCase))
                    .Select(c => c.Clause.ClauseId)
                    .Take(3)
                    .ToList();

            foreach (var fid in fallbackIds)
            {
                if (version.ClausesById.ContainsKey(fid) && !validatedIds.Contains(fid, StringComparer.Ordinal))
                {
                    validatedIds.Add(fid);
                }
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine(body);

        if (validatedIds.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("------------------------------------------------------------");
            sb.AppendLine($"[근거 약관 원문 — 버전 {version.VersionInfo.VersionId} (DB 무변형 원문)]");

            foreach (var clauseId in validatedIds)
            {
                var clause = version.ClausesById[clauseId];
                sb.AppendLine();
                sb.AppendLine($"■ {clause.ArticleTitle} (`{clause.ClauseId}`, p.{clause.SourcePage})");
                if (!string.IsNullOrWhiteSpace(clause.Breadcrumb))
                {
                    sb.AppendLine($"  경로: {clause.Breadcrumb}");
                }

                if (!string.IsNullOrWhiteSpace(clause.ParentLeadText))
                {
                    sb.AppendLine($"  상위 문구: {clause.ParentLeadText}");
                }

                sb.AppendLine(clause.Text);
            }
        }

        sb.AppendLine();
        sb.AppendLine("------------------------------------------------------------");
        sb.AppendLine("※ 추가로 확인하신 서류 내용이나 가입 정보를 이어서 입력하시면 즉시 다시 판단해 드립니다.");

        var disclaimerPath = _settings.Engine.DisclaimerPath;
        if (!string.IsNullOrWhiteSpace(disclaimerPath))
        {
            var disclaimer = _promptProvider.LoadPrompt(disclaimerPath).Trim();
            if (!string.IsNullOrWhiteSpace(disclaimer))
            {
                sb.AppendLine();
                sb.AppendLine(disclaimer);
            }
        }

        return new GuardrailRenderResult
        {
            DisplayMessage = sb.ToString().TrimEnd(),
            StoredMessage = body,
            ValidatedCitedClauseIds = validatedIds,
            DroppedHallucinatedClauseIds = droppedIds
        };
    }

    /// <summary>
    /// CD-09: LLM 출력에 간헐 잔존하는 LaTeX 수식 기호($\rightarrow$, \times 등) 및 JSON \r 깨짐을
    /// 일반 유니코드 기호(→, ×, ≤, ≥ 등)로 결정론적 정제.
    /// </summary>
    public static string SanitizeLatexArtifacts(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = text;
        result = LatexDollarPercentRegex.Replace(result, "$1%");
        result = LatexRightArrowRegex.Replace(result, " → ");
        result = LatexLeftArrowRegex.Replace(result, " ← ");
        result = LatexLeftRightArrowRegex.Replace(result, " ↔ ");
        result = LatexTimesRegex.Replace(result, " × ");
        result = LatexLeRegex.Replace(result, " ≤ ");
        result = LatexGeRegex.Replace(result, " ≥ ");
        result = LatexPercentRegex.Replace(result, "%");
        result = StrayCarriageReturnRegex.Replace(result, string.Empty);
        result = MultiSpaceBeforeArrowRegex.Replace(result, " $1 ");
        return result.Trim();
    }
}
