using System.Text.Json;
using System.Text.Json.Nodes;

namespace InterFacer.Core.Utilities;

/// <summary>
/// JSON 객체의 키 단위 재귀 딥 머지(Deep Merge)를 수행합니다.
/// 설정 파일 병합(appsettings.json + appsettings.Local.json) 및
/// LLM Stage Override AdditionalParameters 병합에 공통 사용됩니다.
/// </summary>
public static class JsonDeepMerger
{
    public static void MergeInto(JsonObject target, JsonObject overrides)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(overrides);

        foreach (var kvp in overrides)
        {
            if (kvp.Value is JsonObject overrideChild &&
                target.TryGetPropertyValue(kvp.Key, out var existingNode) &&
                existingNode is JsonObject existingChild)
            {
                MergeInto(existingChild, overrideChild);
            }
            else
            {
                target[kvp.Key] = kvp.Value?.DeepClone();
            }
        }
    }

    public static Dictionary<string, JsonElement> MergeParameters(
        IReadOnlyDictionary<string, JsonElement>? baseParameters,
        IReadOnlyDictionary<string, JsonElement>? overrideParameters)
    {
        var mergedObject = new JsonObject();

        if (baseParameters is not null)
        {
            foreach (var kvp in baseParameters)
            {
                mergedObject[kvp.Key] = JsonNode.Parse(kvp.Value.GetRawText());
            }
        }

        if (overrideParameters is not null)
        {
            var overrideObject = new JsonObject();
            foreach (var kvp in overrideParameters)
            {
                overrideObject[kvp.Key] = JsonNode.Parse(kvp.Value.GetRawText());
            }

            MergeInto(mergedObject, overrideObject);
        }

        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var kvp in mergedObject)
        {
            var jsonText = kvp.Value?.ToJsonString() ?? "null";
            using var doc = JsonDocument.Parse(jsonText);
            result[kvp.Key] = doc.RootElement.Clone();
        }

        return result;
    }
}
