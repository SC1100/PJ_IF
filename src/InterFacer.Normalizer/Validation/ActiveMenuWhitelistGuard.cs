using System.Text.Encodings.Web;
using System.Text.Json;
using InterFacer.Normalizer.Models;

namespace InterFacer.Normalizer.Validation;

/// <summary>
/// 런타임 Stage 1 및 시뮬레이터에서 AI의 자의적 키워드·태그 창작을 원천 차단하는 닫힌 집합 가드레일.
/// 오직 선택된 계약의 active_menu.json에 등록된 tagId만 통과시키며,
/// 타 보험 상품 태그나 임의 생성 문자열은 예외 발생 없이 안전하게 폐기·기록한다.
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
        var whitelist = activeMenu.MenuItems
            .Select(m => m.TagId)
            .ToHashSet(StringComparer.Ordinal);

        var allowed = new List<string>();
        var dropped = new List<string>();

        foreach (var raw in rawCandidateTags)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) continue;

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

    /// <summary>
    /// data/prompts/stage1_analyzer.md의 {{ACTIVE_CONTRACT_MENU_JSON}} 슬롯에 주입할
    /// 경량 AI 전용 선택 메뉴판 JSON을 생성한다 (내부 matcherTerms 배열은 제외해 프롬프트 토큰 절감).
    /// </summary>
    public static string RenderCompactPromptMenuJson(ContractActiveMenuDocument activeMenu)
    {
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
