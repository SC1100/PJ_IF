using InterFacer.Core.Engine;
using Xunit;

namespace InterFacer.Core.Tests;

public sealed class LlmOutputSanitizerTests
{
    [Fact]
    public void Sanitize_ExtractsThinkBlocks_AndStripsJsonCodeFence()
    {
        const string raw = """
            <think>
            먼저 사용자 입력을 분석합니다.
            </think>
            ```json
            {"status": "ok", "count": 2}
            ```
            """;

        var result = LlmOutputSanitizer.Sanitize(raw, extractJsonObject: true);

        Assert.Equal("먼저 사용자 입력을 분석합니다.", result.ExtractedThinking);
        Assert.Equal("{\"status\": \"ok\", \"count\": 2}", result.CleanedContent);
    }

    [Fact]
    public void Sanitize_CombinesMultipleThinkBlocks_InNaturalTextMode()
    {
        const string raw = "<THINK>첫 번째 생각</THINK>안녕하세요!<think>두 번째 생각</think>";

        var result = LlmOutputSanitizer.Sanitize(raw, extractJsonObject: false);

        Assert.Equal("첫 번째 생각\n\n두 번째 생각", result.ExtractedThinking);
        Assert.Equal("안녕하세요!", result.CleanedContent);
    }

    [Fact]
    public void Sanitize_ExtractsBalancedOutermostJson_IgnoringBracesInsideStringsAndTrailingProse()
    {
        const string raw = """
            요청하신 JSON 결과입니다:
            {"message": "중괄호 {테스트} 및 \"이스케이프\" 포함", "nested": {"ok": true}}
            참고로 {추가 설명}은 무시해 주세요.
            """;

        var result = LlmOutputSanitizer.Sanitize(raw, extractJsonObject: true);

        Assert.Equal(
            "{\"message\": \"중괄호 {테스트} 및 \\\"이스케이프\\\" 포함\", \"nested\": {\"ok\": true}}",
            result.CleanedContent);
        Assert.Null(result.ExtractedThinking);
    }

    [Fact]
    public void Sanitize_HandlesNullOrWhitespaceGracefully()
    {
        var emptyResult = LlmOutputSanitizer.Sanitize("   ", extractJsonObject: true);

        Assert.Equal(string.Empty, emptyResult.CleanedContent);
        Assert.Null(emptyResult.ExtractedThinking);
    }
}
