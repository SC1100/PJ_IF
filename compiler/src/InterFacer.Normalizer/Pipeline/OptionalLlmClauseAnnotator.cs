using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Models;
using InterFacer.Normalizer.Options;

namespace InterFacer.Normalizer.Pipeline;

/// <summary>
/// 외부 설정(llmAnnotator.enabled)이 켜진 경우에만 compiler/prompts/normalizer_tagger.md를 로드해
/// 공통 템플릿 내 tagId 및 fieldId만 닫힌 집합으로 선택하도록 호출하는 선택적 의미 어노테이터.
/// 반환값은 C# 화이트리스트로 한 번 더 검증해 목록 외 문자열 유입을 원천 차단한다.
/// </summary>
public sealed class OptionalLlmClauseAnnotator : ISemanticClauseAnnotator
{
    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly LlmAnnotatorConfig _config;
    private readonly string _workspaceRoot;
    private readonly HttpClient _httpClient;

    public OptionalLlmClauseAnnotator(NormalizationRulesConfig rulesConfig, string workspaceRoot)
    {
        _config = rulesConfig.LlmAnnotator;
        _workspaceRoot = workspaceRoot;
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(Math.Max(5, _config.TimeoutSeconds))
        };
    }

    public (IReadOnlyList<string> SelectedTagIds, IReadOnlyList<string> RequiredFieldIds) SelectFromMasterTemplates(
        NormalizedClause clause,
        MasterTagTemplateDocument masterTagTemplate,
        SheetFieldTemplateDocument sheetFieldTemplate)
    {
        if (!_config.Enabled || string.IsNullOrWhiteSpace(_config.BaseUrl))
        {
            return (Array.Empty<string>(), Array.Empty<string>());
        }

        var promptFullPath = Path.IsPathRooted(_config.PromptPath)
            ? _config.PromptPath
            : Path.Combine(_workspaceRoot, _config.PromptPath);

        if (!File.Exists(promptFullPath))
        {
            return (Array.Empty<string>(), Array.Empty<string>());
        }

        var tagWhitelist = masterTagTemplate.Tags
            .Select(t => t.TagId)
            .ToHashSet(StringComparer.Ordinal);

        var fieldWhitelist = sheetFieldTemplate.Fields
            .Select(f => f.FieldId)
            .ToHashSet(StringComparer.Ordinal);

        var compactTagPayload = JsonSerializer.Serialize(
            masterTagTemplate.Tags.Select(t => new
            {
                tagId = t.TagId,
                layer = t.Layer,
                description = t.Description
            }),
            CompactJsonOptions);

        var compactFieldPayload = JsonSerializer.Serialize(
            sheetFieldTemplate.Fields.Select(f => new
            {
                fieldId = f.FieldId,
                title = f.Title,
                writingGuide = f.WritingGuide
            }),
            CompactJsonOptions);

        var promptTemplate = File.ReadAllText(promptFullPath);
        var systemPrompt = promptTemplate
            .Replace("{{MASTER_TAG_TEMPLATE_JSON}}", compactTagPayload)
            .Replace("{{SHEET_FIELD_TEMPLATE_JSON}}", compactFieldPayload)
            .Replace("{{BREADCRUMB}}", clause.Breadcrumb)
            .Replace("{{CLAUSE_ROLE}}", clause.ClauseRole)
            .Replace("{{PARENT_LEAD_TEXT}}", clause.ParentLeadText ?? "(없음)")
            .Replace("{{CLAUSE_VERBATIM_TEXT}}", clause.Text);

        var endpoint = _config.BaseUrl.TrimEnd('/') + "/chat/completions";
        var requestBody = new
        {
            model = _config.ModelName,
            temperature = 0.0,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = clause.Text }
            }
        };

        using var response = _httpClient.PostAsJsonAsync(endpoint, requestBody).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
        {
            return (Array.Empty<string>(), Array.Empty<string>());
        }

        using var doc = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            return (Array.Empty<string>(), Array.Empty<string>());
        }

        var content = choices[0].GetProperty("message").GetProperty("content").GetString();
        if (string.IsNullOrWhiteSpace(content))
        {
            return (Array.Empty<string>(), Array.Empty<string>());
        }

        using var contentDoc = JsonDocument.Parse(content);
        var allowedTags = ExtractWhitelistedArray(contentDoc.RootElement, "selectedTagIds", tagWhitelist);
        var allowedFields = ExtractWhitelistedArray(contentDoc.RootElement, "requiredFieldIds", fieldWhitelist);

        return (allowedTags, allowedFields);
    }

    private static List<string> ExtractWhitelistedArray(
        JsonElement root,
        string propertyName,
        HashSet<string> whitelist)
    {
        var allowed = new List<string>();
        if (!root.TryGetProperty(propertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return allowed;
        }

        foreach (var item in arr.EnumerateArray())
        {
            var id = item.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(id) &&
                whitelist.Contains(id) &&
                !allowed.Contains(id, StringComparer.Ordinal))
            {
                allowed.Add(id);
            }
        }

        return allowed;
    }
}
