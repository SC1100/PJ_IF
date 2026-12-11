using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using InterFacer.Core.Models;

namespace InterFacer.Core.Engine;

/// <summary>
/// Stage 1 LLM의 자의적 태그 창작을 차단하고 계약 전용 active_menu.json 내 등록 tagId만 통과시키는
/// 닫힌 집합(Closed-Set) 화이트리스트 가드레일(0-토큰 유일 별칭 구제 포함) 및 Stage 1 경량 메뉴 JSON 렌더러.
/// </summary>
public static class ActiveMenuWhitelistGuard
{
    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static (List<string> AllowedTags, List<string> DroppedTags) FilterAllowedTags(
        IEnumerable<string> rawCandidateTags,
        ContractActiveMenuDocument activeMenu)
    {
        ArgumentNullException.ThrowIfNull(rawCandidateTags);
        ArgumentNullException.ThrowIfNull(activeMenu);

        var whitelist = activeMenu.MenuItems
            .Select(m => m.TagId)
            .ToHashSet(StringComparer.Ordinal);

        // 0-토큰 별칭 구제 맵: LLM이 공식 tagId 대신 유의어(예: "제왕절개", "간병비")를 출력했을 때
        // active_menu.json의 matcherTerms/sampleKeywordsForAi에 정확히 유일하게 매핑되는 공식 tagId로 자동 보정
        var uniqueAliasMap = BuildUniqueAliasMap(activeMenu);

        var allowed = new List<string>();
        var dropped = new List<string>();

        foreach (var raw in rawCandidateTags)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                continue;
            }

            if (whitelist.Contains(trimmed))
            {
                if (!allowed.Contains(trimmed, StringComparer.Ordinal))
                {
                    allowed.Add(trimmed);
                }

                continue;
            }

            var compact = NormalizeCompactToken(trimmed);
            if (!string.IsNullOrEmpty(compact) &&
                uniqueAliasMap.TryGetValue(compact, out var rescuedTagId) &&
                rescuedTagId is not null)
            {
                if (!allowed.Contains(rescuedTagId, StringComparer.Ordinal))
                {
                    allowed.Add(rescuedTagId);
                }

                continue;
            }

            if (!dropped.Contains(trimmed, StringComparer.Ordinal))
            {
                dropped.Add(trimmed);
            }
        }

        return (allowed, dropped);
    }

    private static Dictionary<string, string?> BuildUniqueAliasMap(ContractActiveMenuDocument activeMenu)
    {
        // 값이 null이면 복수 tagId에 중복 소속된 모호한 별칭(구제 제외)
        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        void Register(string? term, string tagId)
        {
            var compact = NormalizeCompactToken(term);
            if (compact.Length < 2)
            {
                return;
            }

            if (!map.TryGetValue(compact, out var existing))
            {
                map[compact] = tagId;
            }
            else if (existing is not null && !string.Equals(existing, tagId, StringComparison.Ordinal))
            {
                map[compact] = null;
            }
        }

        foreach (var item in activeMenu.MenuItems)
        {
            Register(item.TagId, item.TagId);
            foreach (var term in item.MatcherTerms)
            {
                Register(term, item.TagId);
            }

            foreach (var sample in item.SampleKeywordsForAi)
            {
                Register(sample, item.TagId);
            }
        }

        return map;
    }

    private static string NormalizeCompactToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        return Regex.Replace(raw.Trim(), @"\s+", string.Empty);
    }

    public static string RenderCompactPromptMenuJson(ContractActiveMenuDocument activeMenu)
    {
        ArgumentNullException.ThrowIfNull(activeMenu);

        var payload = activeMenu.MenuItems.Select(m => new
        {
            tagId = m.TagId,
            layer = m.Layer,
            description = m.Description,
            sampleKeywords = m.SampleKeywordsForAi
        });

        return JsonSerializer.Serialize(payload, CompactJsonOptions);
    }
}
