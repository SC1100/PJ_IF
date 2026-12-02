using System.Text.RegularExpressions;
using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Models;
using InterFacer.Normalizer.Options;

namespace InterFacer.Normalizer.Pipeline;

/// <summary>
/// Stage N3a 구현체: 약관 내 인용된 외부 법률·시행령·시행규칙·고시와 조·항·별표 번호를
/// 외부 규칙(normalization_rules.json)에 기반하여 100% 결정론적으로 추출·역색인한다.
/// (외부 법령 원문을 임의로 검색·생성하지 않고 인용 관계만 정확히 기록)
/// </summary>
public sealed class StatuteCitationExtractor : IStatuteCitationExtractor
{
    private static readonly Regex BracketRegex = new(
        @"[「｢]([^」｣]+)[」｣]",
        RegexOptions.Compiled);

    private static readonly Regex ImmediateProvisionChainRegex = new(
        @"^\s*(?<chain>(?:(?:제\s*\d+\s*(?:조|장)(?:의\s*\d+)?(?:\s*제\s*\d+\s*항)?(?:\s*제\s*\d+\s*호)?(?:\s*부터\s*제\s*\d+\s*조(?:의\s*\d+)?\s*까지)?(?:\s*\(\s*\[?별표(?:\s*\d+(?:의\s*\d+)?)?\]?[^)]*\))?|\[별표\]|\[?별표\s*\d+(?:의\s*\d+)?\]?)(?:\s*,\s*|\s*및\s*|\s*또는\s*)?)+)",
        RegexOptions.Compiled);

    private static readonly Regex ProvisionTokenRegex = new(
        @"제\s*\d+\s*조(?:의\s*\d+)?\s*부터\s*제\s*\d+\s*조(?:의\s*\d+)?\s*까지|제\s*\d+\s*(?:조|장)(?:의\s*\d+)?(?:\s*제\s*\d+\s*항)?(?:\s*제\s*\d+\s*호)?|별표\s*\d+(?:의\s*\d+)?|\[별표\]",
        RegexOptions.Compiled);

    private static readonly Regex SecondaryLawInParensRegex = new(
        @"(?:동법\s*|같은\s*(?:법|영|규칙)\s*)?(?:시행령|시행규칙|법률)\s*[^)]*",
        RegexOptions.Compiled);

    private static readonly Regex SameLawEnfRuleRegex = new(
        @"(?:동법|같은\s*법)\s*(?<subType>시행규칙|시행령)",
        RegexOptions.Compiled);

    private static readonly Regex SameLawArticleRegex = new(
        @"(?:동법|같은\s*법)\s*(?<art>제\s*\d+\s*조(?:의\s*\d+)?(?:\s*제\s*\d+\s*항)?(?:\s*제\s*\d+\s*호)?)",
        RegexOptions.Compiled);

    private static readonly Regex UnbracketedKnownLawRegex = new(
        @"(?<![「｢가-힣])(?<law>민법|상법|의료법|약사법)\s*(?<art>제\s*\d+\s*조(?:의\s*\d+)?)",
        RegexOptions.Compiled);

    private readonly StatuteExtractionConfig _config;
    private readonly List<Regex> _validIndicators;
    private readonly HashSet<string> _ignoredTitles;

    public StatuteCitationExtractor(NormalizationRulesConfig rulesConfig)
    {
        _config = rulesConfig.StatuteExtraction;
        _validIndicators = _config.ValidTitleIndicators
            .Select(p => new Regex(p, RegexOptions.Compiled))
            .ToList();
        _ignoredTitles = new HashSet<string>(_config.IgnoredBracketTitles, StringComparer.Ordinal);
    }

    public (ExternalReferencesDocument ExternalRefs, IReadOnlyDictionary<string, List<string>> ClauseToStatuteIds)
        ExtractCitations(string versionId, IReadOnlyList<NormalizedClause> clauses)
    {
        var refMap = new Dictionary<string, StatuteReferenceEntry>(StringComparer.Ordinal);
        var clauseToRefs = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var clause in clauses)
        {
            var clauseRefIds = new List<string>();
            var segments = new List<string>();
            if (!string.IsNullOrWhiteSpace(clause.ParentLeadText))
            {
                segments.Add(clause.ParentLeadText!);
            }
            segments.Add(clause.Text);

            foreach (var segment in segments)
            {
                ExtractFromSegment(segment, clause.ClauseId, refMap, clauseRefIds);
            }

            clauseToRefs[clause.ClauseId] = clauseRefIds.Distinct(StringComparer.Ordinal).ToList();
        }

        var orderedRefs = refMap.Values
            .OrderBy(r => r.LawTitle, StringComparer.Ordinal)
            .ThenBy(r => string.Join(",", r.Provisions), StringComparer.Ordinal)
            .ToList();

        var lawSummaries = orderedRefs
            .GroupBy(r => new { r.LawTitle, r.LawCategory })
            .Select(g => new LawAggregateSummary
            {
                LawTitle = g.Key.LawTitle,
                LawCategory = g.Key.LawCategory,
                AllCitedProvisions = g.SelectMany(x => x.Provisions)
                    .Distinct(StringComparer.Ordinal)
                    .ToList(),
                CitingClauseCount = g.SelectMany(x => x.CitedByClauseIds)
                    .Distinct(StringComparer.Ordinal)
                    .Count()
            })
            .OrderBy(s => s.LawTitle, StringComparer.Ordinal)
            .ToList();

        var doc = new ExternalReferencesDocument
        {
            VersionId = versionId,
            TotalDistinctLaws = lawSummaries.Count,
            TotalCitationEntries = orderedRefs.Count,
            LawSummary = lawSummaries,
            StatuteReferences = orderedRefs
        };

        return (doc, clauseToRefs);
    }

    public StatuteCandidatesDocument CollectNewStatuteCandidates(
        RawPolicySourceDocument source,
        ExternalReferencesDocument externalRefs,
        MasterStatuteTemplateDocument existingStatuteTemplate)
    {
        var knownRefIds = new HashSet<string>(
            existingStatuteTemplate.Entries
                .Where(e => !string.IsNullOrWhiteSpace(e.StatuteRefId))
                .Select(e => e.StatuteRefId),
            StringComparer.Ordinal);

        var candidates = externalRefs.StatuteReferences
            .Where(r => !knownRefIds.Contains(r.StatuteRefId))
            .Select(r => new StatuteCandidateItem
            {
                StatuteRefId = r.StatuteRefId,
                LawTitle = r.LawTitle,
                LawCategory = r.LawCategory,
                Provisions = r.Provisions.ToList(),
                RawCitations = r.RawCitations.ToList(),
                CitedByClauseIds = r.CitedByClauseIds.ToList(),
                ReviewStatus = "PendingStatuteDictionaryEntry"
            })
            .ToList();

        return new StatuteCandidatesDocument
        {
            DomainId = source.DomainId,
            GeneratedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            SourceContractGroupId = source.ContractGroupId,
            SourceVersionId = source.VersionId,
            Candidates = candidates
        };
    }

    private void ExtractFromSegment(
        string text,
        string clauseId,
        Dictionary<string, StatuteReferenceEntry> refMap,
        List<string> clauseRefIds)
    {
        var matches = BracketRegex.Matches(text);
        var validMatches = new List<(Match Match, string CleanTitle)>();

        foreach (Match m in matches)
        {
            var normalizedInner = Regex.Replace(m.Groups[1].Value, @"\s+", " ").Trim();
            var cleanTitle = Regex.Replace(
                normalizedInner,
                @"\s*\([^)]*(?:고시|예규|훈령|법률|시행령|규칙)\)\s*$",
                string.Empty).Trim();
            cleanTitle = cleanTitle.Replace('ㆍ', '·');

            if (_ignoredTitles.Contains(cleanTitle))
            {
                continue;
            }

            if (_validIndicators.Any(rx => rx.IsMatch(cleanTitle)))
            {
                validMatches.Add((m, cleanTitle));
            }
        }

        for (var i = 0; i < validMatches.Count; i++)
        {
            var (match, lawTitle) = validMatches[i];
            var afterStart = match.Index + match.Length;
            var afterEnd = i + 1 < validMatches.Count ? validMatches[i + 1].Match.Index : text.Length;
            var followingSlice = text.Substring(afterStart, afterEnd - afterStart);

            var provisions = new List<string>();
            var rawCitation = match.Value;

            // 1) 괄호 직후 이어지는 조/항/별표 체인 추출 (괄호 내 타 하위법령 표기 제거 후 토큰화하여 오염 방지)
            var chainMatch = ImmediateProvisionChainRegex.Match(followingSlice);
            if (chainMatch.Success)
            {
                var chainStr = chainMatch.Groups["chain"].Value;
                rawCitation = (match.Value + " " + Regex.Replace(chainStr, @"\s+", " ").Trim()).Trim();
                var sanitizedChain = SecondaryLawInParensRegex.Replace(chainStr, string.Empty);
                foreach (Match tok in ProvisionTokenRegex.Matches(sanitizedChain))
                {
                    provisions.Add(NormalizeProvisionToken(tok.Value));
                }
            }

            // 2) 같은 문장 내 '동법 제XX조' 대용어(Anaphora) 결합
            foreach (Match sameArt in SameLawArticleRegex.Matches(followingSlice))
            {
                provisions.Add(NormalizeProvisionToken(sameArt.Groups["art"].Value));
            }

            RegisterCitation(lawTitle, provisions, rawCitation, clauseId, refMap, clauseRefIds);

            // 3) '동법 시행규칙' / '동법 시행령' 파생 인용 처리
            foreach (Match subLawMatch in SameLawEnfRuleRegex.Matches(followingSlice))
            {
                var derivedLawTitle = $"{lawTitle} {subLawMatch.Groups["subType"].Value}";
                RegisterCitation(derivedLawTitle, new List<string>(), subLawMatch.Value, clauseId, refMap, clauseRefIds);
            }
        }

        // 4) 꺾쇠 없이 표기된 명시적 법조문 (예: '민법 제768조', '의료법 제3조')
        foreach (Match unbracketed in UnbracketedKnownLawRegex.Matches(text))
        {
            var lawTitle = unbracketed.Groups["law"].Value;
            var provision = NormalizeProvisionToken(unbracketed.Groups["art"].Value);
            RegisterCitation(lawTitle, new List<string> { provision }, unbracketed.Value, clauseId, refMap, clauseRefIds);
        }
    }

    private void RegisterCitation(
        string lawTitle,
        List<string> provisions,
        string rawCitation,
        string clauseId,
        Dictionary<string, StatuteReferenceEntry> refMap,
        List<string> clauseRefIds)
    {
        var distinctProvisions = provisions
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var slug = ResolveLawSlug(lawTitle);
        var category = ClassifyLawCategory(lawTitle);

        // 다중 계약 간 법령 사전(master_statute_template.json) 100% 재사용을 위해
        // 복수 조문·별표가 한 문장에 연속 인용되더라도 개별 조·별표 단위 원자 좌표(statute::{slug}::{single_prov})로 분리 등록한다.
        var atomicTargets = distinctProvisions.Count > 0
            ? distinctProvisions.Select(p => (ProvKey: ToAsciiProvisionSlug(p), ProvList: new List<string> { p }))
            : new[] { (ProvKey: "general", ProvList: new List<string>()) };

        foreach (var (provKey, provList) in atomicTargets)
        {
            var statuteRefId = $"statute::{slug}::{provKey}";

            if (!refMap.TryGetValue(statuteRefId, out var entry))
            {
                entry = new StatuteReferenceEntry
                {
                    StatuteRefId = statuteRefId,
                    LawTitle = lawTitle,
                    LawCategory = category,
                    Provisions = provList
                };
                refMap[statuteRefId] = entry;
            }
            else if (lawTitle.Length > entry.LawTitle.Length)
            {
                // 약관 내 조사 생략 표기('요양급여 기준에 관한 규칙')와 정식 표기('요양급여의 기준에 관한 규칙') 병합 시 정식 명칭 유지
                entry.LawTitle = lawTitle;
            }

            if (!entry.RawCitations.Contains(rawCitation, StringComparer.Ordinal))
            {
                entry.RawCitations.Add(rawCitation);
            }

            if (!entry.CitedByClauseIds.Contains(clauseId, StringComparer.Ordinal))
            {
                entry.CitedByClauseIds.Add(clauseId);
            }

            clauseRefIds.Add(statuteRefId);
        }
    }

    private string ClassifyLawCategory(string lawTitle)
    {
        foreach (var rule in _config.CategoryRules)
        {
            if (Regex.IsMatch(lawTitle, rule.Pattern))
            {
                return rule.Category;
            }
        }
        return "기타법규";
    }

    private string ResolveLawSlug(string lawTitle)
    {
        if (_config.LawSlugMap.TryGetValue(lawTitle, out var mapped))
        {
            return mapped;
        }

        var sanitized = Regex.Replace(lawTitle, @"[^\w가-힣]+", "_").Trim('_');
        return sanitized;
    }

    private static string NormalizeProvisionToken(string raw)
    {
        return Regex.Replace(raw, @"\s+", string.Empty).Trim('[', ']');
    }

    private static string ToAsciiProvisionSlug(string prov)
    {
        var s = prov
            .Replace("부터제", "_to_art")
            .Replace("부터", "_to_")
            .Replace("까지", string.Empty)
            .Replace("별표", "tbl")
            .Replace("조의", "-")
            .Replace("조제", "-")
            .Replace("항제", "-")
            .Replace("제", "art")
            .Replace("조", string.Empty)
            .Replace("항", string.Empty)
            .Replace("호", string.Empty)
            .Replace("장", "ch")
            .Replace("의", "-");
        return Regex.Replace(s, @"[^a-zA-Z0-9_\-]", string.Empty);
    }
}
