using System.Text.RegularExpressions;
using InterFacer.Core.Models;

namespace InterFacer.Core.Engine;

/// <summary>
/// 계약 전용 메뉴판(active_menu.json) 기반 0-토큰 선매칭기.
/// 1글자 한글 단일 명사 조사 경계, 영문 약어 경계, '비'/'미' 부정 접두사 보호,
/// KCD 질병분류코드 범위 매칭 및 implies BFS 확장을 결정론적으로 수행합니다.
/// </summary>
public sealed class KeywordTagMatcher
{
    private static readonly Regex UtteranceKcdRegex = new(
        @"\b(?<prefix>[A-Z])(?<num>\d{2})(?:\.(?<sub>\d+))?\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly ContractActiveMenuDocument _activeMenu;
    private readonly string _particleGroupPattern;
    private readonly Dictionary<string, Regex> _singleCharRegexCache = new(StringComparer.Ordinal);

    public KeywordTagMatcher(ContractActiveMenuDocument activeMenu)
    {
        _activeMenu = activeMenu ?? throw new ArgumentNullException(nameof(activeMenu));

        var orderedParticles = activeMenu.SingleCharKoreanParticles
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .OrderByDescending(p => p.Length)
            .Select(Regex.Escape)
            .ToList();

        _particleGroupPattern = orderedParticles.Count > 0
            ? string.Join("|", orderedParticles)
            : "이|가|을|를|은|는|도|만|에|로|의";
    }

    public IReadOnlyList<string> MatchUtterance(string utterance)
    {
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return Array.Empty<string>();
        }

        var compactUtterance = Regex.Replace(utterance, @"\s+", string.Empty);
        var matchedTags = new List<string>();

        foreach (var item in _activeMenu.MenuItems)
        {
            var termHit = item.MatcherTerms
                .Any(term => IsTermMatched(utterance, compactUtterance, term));

            var codeHit = MatchesAnyKcdPattern(utterance, item.CodePatterns);

            if ((termHit || codeHit) && !matchedTags.Contains(item.TagId, StringComparer.Ordinal))
            {
                matchedTags.Add(item.TagId);
            }
        }

        return matchedTags;
    }

    public static (List<string> ExpandedTags, List<string> ImpliedAddedTags) ExpandImpliedTags(
        IEnumerable<string> directTags,
        ContractActiveMenuDocument activeMenu)
    {
        ArgumentNullException.ThrowIfNull(directTags);
        ArgumentNullException.ThrowIfNull(activeMenu);

        var itemMap = activeMenu.MenuItems.ToDictionary(m => m.TagId, StringComparer.Ordinal);
        var expanded = new List<string>();
        var impliedAdded = new List<string>();
        var queue = new Queue<string>();

        foreach (var t in directTags.Distinct(StringComparer.Ordinal))
        {
            if (!itemMap.ContainsKey(t))
            {
                continue;
            }

            expanded.Add(t);
            queue.Enqueue(t);
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!itemMap.TryGetValue(current, out var item))
            {
                continue;
            }

            foreach (var imp in item.Implies)
            {
                if (itemMap.ContainsKey(imp) && !expanded.Contains(imp, StringComparer.Ordinal))
                {
                    expanded.Add(imp);
                    impliedAdded.Add(imp);
                    queue.Enqueue(imp);
                }
            }
        }

        return (expanded, impliedAdded);
    }

    private bool IsTermMatched(string originalUtterance, string compactUtterance, string rawTerm)
    {
        var compactTerm = Regex.Replace(rawTerm, @"\s+", string.Empty);
        if (string.IsNullOrEmpty(compactTerm))
        {
            return false;
        }

        // 1글자 한글 단일 명사(혹, 약, 점, 암, 침, 돌 등): 어절 시작 + 조사/비한글 경계 검사
        if (compactTerm.Length == 1)
        {
            if (!_singleCharRegexCache.TryGetValue(compactTerm, out var rx))
            {
                var esc = Regex.Escape(compactTerm);
                var pattern = $@"(?<![가-힣A-Za-z0-9]){esc}(?=$|[^가-힣A-Za-z0-9]|(?:{_particleGroupPattern})(?=$|[^가-힣]))";
                rx = new Regex(pattern, RegexOptions.Compiled | RegexOptions.IgnoreCase);
                _singleCharRegexCache[compactTerm] = rx;
            }

            return rx.IsMatch(originalUtterance);
        }

        // 영문 약어(CT, MRI, FIMS 등): 영문자 경계 보호, 한글 접미('CT찍음') 허용
        if (compactTerm.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z'))
        {
            var esc = Regex.Escape(compactTerm);
            return Regex.IsMatch(originalUtterance, $@"(?<![A-Za-z]){esc}(?![A-Za-z])", RegexOptions.IgnoreCase);
        }

        // 2글자 이상 한글 명사/표현: 부정 접두사('비', '미') 충돌 방지
        if (compactTerm[0] is not ('비' or '미'))
        {
            var esc = Regex.Escape(compactTerm);
            return Regex.IsMatch(compactUtterance, $@"(?<![비미]){esc}", RegexOptions.IgnoreCase);
        }

        return compactUtterance.Contains(compactTerm, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesAnyKcdPattern(string utterance, List<string> patterns)
    {
        if (patterns.Count == 0)
        {
            return false;
        }

        var codesInUtterance = UtteranceKcdRegex.Matches(utterance);
        if (codesInUtterance.Count == 0)
        {
            return false;
        }

        foreach (Match codeMatch in codesInUtterance)
        {
            var fullCode = codeMatch.Value.ToUpperInvariant();
            var letter = char.ToUpperInvariant(codeMatch.Groups["prefix"].Value[0]);
            var majorNum = int.Parse(codeMatch.Groups["num"].Value);

            foreach (var pattern in patterns)
            {
                var cleanPattern = pattern.Trim().ToUpperInvariant();
                if (cleanPattern.Contains('-'))
                {
                    var parts = cleanPattern.Split('-', 2);
                    if (parts[0].Length >= 3 && parts[1].Length >= 3 &&
                        parts[0][0] == letter && parts[1][0] == letter &&
                        int.TryParse(parts[0].Substring(1, 2), out var startNum) &&
                        int.TryParse(parts[1].Substring(1, 2), out var endNum) &&
                        majorNum >= startNum && majorNum <= endNum)
                    {
                        return true;
                    }
                }
                else if (fullCode.Equals(cleanPattern, StringComparison.Ordinal) ||
                         (cleanPattern.Length == 3 && fullCode.StartsWith(cleanPattern, StringComparison.Ordinal)))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
