using System.Text.RegularExpressions;
using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Options;

namespace InterFacer.Normalizer.Pipeline;

/// <summary>
/// Stage N3b 구현체: KCD 질병코드 패턴 추출, 단서('다만') 유무에 따른 단락평가 안전 마커(exclusionMode),
/// 그리고 전체 진료 건 면책(EncounterWide) vs 특정 세부 비용·약제·재료·부대비 항목 한정 면책(ItemSpecific)을
/// 외부 규칙(normalization_rules.json) 기반으로 결정론적 판별한다.
/// </summary>
public sealed class RuleMarkerExtractor : IRuleMarkerExtractor
{
    private static readonly Regex KcdRangeOrCodeRegex = new(
        @"\b[A-Z]\d{2}(?:\.\d+)?(?:\s*[∼~-]\s*[A-Z]\d{2}(?:\.\d+)?)?\b",
        RegexOptions.Compiled);

    private readonly List<string> _exceptionMarkers;
    private readonly List<string> _itemSpecificMarkers;
    private readonly List<Regex> _ignoredParentheticalPatterns;

    public RuleMarkerExtractor(NormalizationRulesConfig rulesConfig)
    {
        _exceptionMarkers = rulesConfig.ProvisoDetection.ExceptionMarkers;
        _itemSpecificMarkers = rulesConfig.ExclusionScopeDetection.ItemSpecificMarkers;
        _ignoredParentheticalPatterns = rulesConfig.TextMaskingForTagScan.IgnoredParentheticalPatterns
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => new Regex(p, RegexOptions.Compiled))
            .ToList();
    }

    public IReadOnlyList<string> ExtractKcdCodes(string text)
    {
        var results = new List<string>();
        foreach (Match match in KcdRangeOrCodeRegex.Matches(text))
        {
            var normalized = Regex.Replace(match.Value, @"\s+", string.Empty)
                .Replace('∼', '-')
                .Replace('~', '-');
            if (!results.Contains(normalized, StringComparer.Ordinal))
            {
                results.Add(normalized);
            }
        }
        return results;
    }

    public string DetermineExclusionMode(string clauseRole, string verbatimText, string? parentLeadText = null)
    {
        if (!string.Equals(clauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase))
        {
            return "None";
        }

        foreach (var marker in _exceptionMarkers)
        {
            if (verbatimText.Contains(marker, StringComparison.Ordinal) ||
                (!string.IsNullOrWhiteSpace(parentLeadText) && parentLeadText.Contains(marker, StringComparison.Ordinal)))
            {
                return "ConditionalWithException";
            }
        }

        return "StrictShortCircuit";
    }

    public string DetermineExclusionScope(string clauseRole, string verbatimText)
    {
        if (!string.Equals(clauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase))
        {
            return "None";
        }

        var maskedText = verbatimText;
        foreach (var rx in _ignoredParentheticalPatterns)
        {
            maskedText = rx.Replace(maskedText, " ");
        }

        foreach (var marker in _itemSpecificMarkers)
        {
            if (!string.IsNullOrWhiteSpace(marker) &&
                maskedText.Contains(marker, StringComparison.Ordinal))
            {
                return "ItemSpecific";
            }
        }

        return "EncounterWide";
    }
}
