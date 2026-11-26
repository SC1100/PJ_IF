using System.Text.Encodings.Web;
using System.Text.Json;
using InterFacer.Core.Models;

namespace InterFacer.Core.Engine;

/// <summary>
/// Stage 1 LLM의 자의적 태그 창작을 차단하고 계약 전용 active_menu.json 내 등록 tagId만 통과시키는
/// 닫힌 집합(Closed-Set) 화이트리스트 가드레일 및 Stage 1 경량 메뉴 JSON 렌더러.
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
            }
            else if (!dropped.Contains(trimmed, StringComparer.Ordinal))
            {
                dropped.Add(trimmed);
            }
        }

        return (allowed, dropped);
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
