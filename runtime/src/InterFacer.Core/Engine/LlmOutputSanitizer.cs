using System.Text;
using System.Text.RegularExpressions;

namespace InterFacer.Core.Engine;

public sealed record SanitizedLlmOutput(
    string CleanedContent,
    string? ExtractedThinking);

/// <summary>
/// 경량·추론 모델(Ollama/Qwen/Gemma/DeepSeek 등)의 응답에서
/// &lt;think&gt;...&lt;/think&gt; 추론 블록과 마크다운 코드펜스를 비파괴 분리·제거하고,
/// JSON 모드일 때 최외곽 JSON 객체를 안전하게 추출합니다.
/// </summary>
public static partial class LlmOutputSanitizer
{
    [GeneratedRegex(@"<think>(.*?)</think>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ThinkBlockRegex();

    [GeneratedRegex(@"```(?:json)?\s*\r?\n?(.*?)\r?\n?```", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex CodeFenceRegex();

    public static SanitizedLlmOutput Sanitize(string? rawContent, bool extractJsonObject = false)
    {
        if (string.IsNullOrEmpty(rawContent))
        {
            return new SanitizedLlmOutput(string.Empty, null);
        }

        var thinkingParts = new List<string>();
        var withoutThink = ThinkBlockRegex().Replace(rawContent, match =>
        {
            var inner = match.Groups[1].Value.Trim();
            if (!string.IsNullOrEmpty(inner))
            {
                thinkingParts.Add(inner);
            }

            return string.Empty;
        });

        var cleaned = withoutThink.Trim();
        var extractedThinking = thinkingParts.Count > 0
            ? string.Join("\n\n", thinkingParts)
            : null;

        if (extractJsonObject)
        {
            cleaned = StripCodeFenceIfPresent(cleaned, preferFenceExtraction: true);
            cleaned = ExtractOutermostJsonObject(cleaned);
        }
        else
        {
            cleaned = StripCodeFenceIfPresent(cleaned, preferFenceExtraction: false);
        }

        return new SanitizedLlmOutput(cleaned.Trim(), extractedThinking);
    }

    private static string StripCodeFenceIfPresent(string text, bool preferFenceExtraction)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var trimmed = text.Trim();

        // 전체가 단일 코드펜스로 감싸진 경우 언래핑
        if (trimmed.StartsWith("```", StringComparison.Ordinal) &&
            trimmed.EndsWith("```", StringComparison.Ordinal))
        {
            var fullMatch = CodeFenceRegex().Match(trimmed);
            if (fullMatch.Success && fullMatch.Index == 0 && fullMatch.Length == trimmed.Length)
            {
                return fullMatch.Groups[1].Value.Trim();
            }
        }

        // JSON 추출 모드에서는 설명 문구 사이에 끼어 있는 코드펜스 내부를 우선 사용
        if (preferFenceExtraction)
        {
            var innerMatch = CodeFenceRegex().Match(trimmed);
            if (innerMatch.Success)
            {
                return innerMatch.Groups[1].Value.Trim();
            }
        }

        return trimmed;
    }

    private static string ExtractOutermostJsonObject(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var trimmed = text.Trim();
        var startIndex = trimmed.IndexOf('{');
        if (startIndex < 0)
        {
            return trimmed;
        }

        // 문자열 리터럴과 이스케이프를 존중하며 첫 최외곽 { ... } 균형 범위를 탐색
        var depth = 0;
        var inString = false;
        var escaped = false;

        for (var i = startIndex; i < trimmed.Length; i++)
        {
            var c = trimmed[i];

            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (c == '"')
            {
                inString = true;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return trimmed.Substring(startIndex, i - startIndex + 1).Trim();
                }
            }
        }

        // 닫힘이 불완전하더라도 마지막 '}'까지 슬라이싱해 복구 재시도 오류 메시지를 명확히 함
        var lastBrace = trimmed.LastIndexOf('}');
        if (lastBrace > startIndex)
        {
            return trimmed.Substring(startIndex, lastBrace - startIndex + 1).Trim();
        }

        return trimmed.Substring(startIndex).Trim();
    }
}
