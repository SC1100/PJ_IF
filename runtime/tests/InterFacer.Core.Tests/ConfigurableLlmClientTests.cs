using System.Net;
using System.Text;
using System.Text.Json;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Infrastructure.Llm;
using Xunit;

namespace InterFacer.Core.Tests;

public sealed class ConfigurableLlmClientTests
{
    [Theory]
    [InlineData("http://localhost:11434/v1", "http://localhost:11434/v1/chat/completions")]
    [InlineData("http://localhost:11434/v1/", "http://localhost:11434/v1/chat/completions")]
    [InlineData("http://localhost:11434/v1/chat/completions", "http://localhost:11434/v1/chat/completions")]
    [InlineData("http://localhost:11434/v1/chat/completions/", "http://localhost:11434/v1/chat/completions")]
    public void BuildChatCompletionsUri_NormalizesTrailingSlashAndDuplicateSuffix(string input, string expected)
    {
        var uri = ConfigurableLlmClient.BuildChatCompletionsUri(input);
        Assert.Equal(expected, uri.ToString());
    }

    [Fact]
    public void ResolveApiKey_SupportsEmpty_Literal_AndEnvVar()
    {
        Assert.Null(ConfigurableLlmClient.ResolveApiKey(""));
        Assert.Null(ConfigurableLlmClient.ResolveApiKey("   "));
        Assert.Equal("raw-secret-key", ConfigurableLlmClient.ResolveApiKey("raw-secret-key"));
        Assert.Equal(
            "env-secret-key",
            ConfigurableLlmClient.ResolveApiKey("ENV:INTERFACER_TEST_KEY", name => name == "INTERFACER_TEST_KEY" ? "env-secret-key" : null));

        Assert.Throws<InvalidOperationException>(() =>
            ConfigurableLlmClient.ResolveApiKey("ENV:UNSET_KEY", _ => null));
    }

    [Fact]
    public async Task CompleteAsync_MergesStageParameters_ProtectsCoreKeys_AndResolvesEnvAuthHeader()
    {
        var settings = CreateTestSettings(apiKey: "ENV:MY_API_KEY");
        settings.Llm.Default.AdditionalParameters = ParseParameters("""
            {
              "temperature": 0.2,
              "top_p": 0.9,
              "keep_alive": "30m",
              "model": "hijack-attempt",
              "messages": "hijack-attempt",
              "stream": true,
              "response_format": "hijack-attempt",
              "options": {
                "num_ctx": 8192,
                "seed": 42
              }
            }
            """);
        settings.Llm.Stage1Override = new LlmStageOverrideProfile
        {
            ModelName = "stage1-override-model",
            AdditionalParameters = ParseParameters("""
                {
                  "temperature": 0.0,
                  "options": {
                    "num_ctx": 4096
                  }
                }
                """)
        };

        Uri? capturedUri = null;
        string? capturedAuth = null;
        string? capturedBody = null;

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            capturedUri = req.RequestUri;
            capturedAuth = req.Headers.Authorization?.ToString();
            capturedBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();

            return CreateChatCompletionResponse("<think>분석 중</think>{\"ok\":true}", promptTokens: 120, completionTokens: 25);
        });

        using var httpClient = new HttpClient(handler);
        using var client = new ConfigurableLlmClient(
            settings,
            httpClient,
            env => env == "MY_API_KEY" ? "secret-from-env" : null);

        var result = await client.CompleteAsync(new LlmCompletionRequest
        {
            StageRole = LlmStageRole.Stage1Analyzer,
            RequireJsonObject = true,
            Messages = new[] { LlmChatMessage.User("테스트") }
        });

        Assert.Equal("http://localhost:11434/v1/chat/completions", capturedUri?.ToString());
        Assert.Equal("Bearer secret-from-env", capturedAuth);
        Assert.Equal("{\"ok\":true}", result.CleanedContent);
        Assert.Equal("분석 중", result.ExtractedThinking);
        Assert.Equal(120, result.PromptTokens);
        Assert.Equal(25, result.CompletionTokens);

        using var sentDoc = JsonDocument.Parse(capturedBody!);
        var root = sentDoc.RootElement;
        Assert.Equal("stage1-override-model", root.GetProperty("model").GetString());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("messages").ValueKind);
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal("json_object", root.GetProperty("response_format").GetProperty("type").GetString());
        Assert.Equal(0.0, root.GetProperty("temperature").GetDouble(), 4);
        Assert.Equal(0.9, root.GetProperty("top_p").GetDouble(), 4);
        Assert.Equal("30m", root.GetProperty("keep_alive").GetString());
        Assert.Equal(4096, root.GetProperty("options").GetProperty("num_ctx").GetInt32());
        Assert.Equal(42, root.GetProperty("options").GetProperty("seed").GetInt32());
    }

    [Fact]
    public async Task CompleteAsync_OmitsAuthorizationHeader_WhenApiKeyIsEmpty()
    {
        var settings = CreateTestSettings(apiKey: "");
        string? capturedAuth = "not-checked";

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            capturedAuth = req.Headers.Authorization?.ToString();
            return CreateChatCompletionResponse("안녕하세요");
        });

        using var httpClient = new HttpClient(handler);
        using var client = new ConfigurableLlmClient(settings, httpClient);

        var result = await client.CompleteAsync(new LlmCompletionRequest
        {
            StageRole = LlmStageRole.DefaultChat,
            Messages = new[] { LlmChatMessage.User("안녕") }
        });

        Assert.Null(capturedAuth);
        Assert.Equal("안녕하세요", result.CleanedContent);
    }

    [Fact]
    public async Task CompleteStructuredAsync_RetriesWithErrorContext_AndSucceedsOnRepair()
    {
        var settings = CreateTestSettings(apiKey: "");
        settings.Engine.MaxJsonRetryCount = 2;

        var capturedPayloads = new List<string>();
        var callCount = 0;

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            capturedPayloads.Add(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            callCount++;

            return callCount switch
            {
                1 => CreateChatCompletionResponse("죄송합니다, JSON이 아닙니다."),
                2 => CreateChatCompletionResponse("```json\n{\"status\":\"\",\"count\":1}\n```"),
                _ => CreateChatCompletionResponse("<think>수정함</think>```json\n{\"status\":\"ok\",\"count\":3}\n```")
            };
        });

        using var httpClient = new HttpClient(handler);
        using var client = new ConfigurableLlmClient(settings, httpClient);

        var (parsed, raw) = await client.CompleteStructuredAsync<SampleStructuredDto>(
            new LlmCompletionRequest
            {
                StageRole = LlmStageRole.Stage1Analyzer,
                RequireJsonObject = true,
                Messages = new[] { LlmChatMessage.User("JSON으로 답해줘") }
            },
            customValidator: dto => string.IsNullOrWhiteSpace(dto.Status) ? "status는 필수입니다." : null);

        Assert.Equal(3, callCount);
        Assert.Equal("ok", parsed.Status);
        Assert.Equal(3, parsed.Count);
        Assert.Equal(2, raw.RepairAttemptsUsed);
        Assert.Equal("수정함", raw.ExtractedThinking);
        Assert.Contains("status는 필수입니다.", capturedPayloads[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompleteStructuredAsync_ThrowsLlmStructuredOutputException_WhenRetriesExhausted()
    {
        var settings = CreateTestSettings(apiKey: "");
        settings.Engine.MaxJsonRetryCount = 1;

        var callCount = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            callCount++;
            return CreateChatCompletionResponse("계속 깨진 응답 {not valid");
        });

        using var httpClient = new HttpClient(handler);
        using var client = new ConfigurableLlmClient(settings, httpClient);

        var ex = await Assert.ThrowsAsync<LlmStructuredOutputException>(() =>
            client.CompleteStructuredAsync<SampleStructuredDto>(new LlmCompletionRequest
            {
                StageRole = LlmStageRole.Stage1Analyzer,
                RequireJsonObject = true,
                Messages = new[] { LlmChatMessage.User("테스트") }
            }));

        Assert.Equal(2, callCount);
        Assert.Equal(2, ex.AttemptsMade);
        Assert.Contains("JSON 파싱 오류", ex.LastValidationError, StringComparison.Ordinal);
    }

    private static InterFacerSettings CreateTestSettings(string apiKey) => new()
    {
        Llm = new LlmSettings
        {
            Default = new LlmEndpointProfile
            {
                ProviderType = "OpenAiCompatible",
                BaseUrl = "http://localhost:11434/v1/",
                ModelName = "base-model",
                ApiKey = apiKey,
                TimeoutSeconds = 30
            }
        }
    };

    private static Dictionary<string, JsonElement> ParseParameters(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var dict = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            dict[prop.Name] = prop.Value.Clone();
        }

        return dict;
    }

    private static HttpResponseMessage CreateChatCompletionResponse(
        string content,
        int? promptTokens = null,
        int? completionTokens = null)
    {
        var payload = new
        {
            choices = new[]
            {
                new
                {
                    message = new
                    {
                        role = "assistant",
                        content
                    }
                }
            },
            usage = promptTokens.HasValue || completionTokens.HasValue
                ? new { prompt_tokens = promptTokens, completion_tokens = completionTokens }
                : null
        };

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
    }

    private sealed class SampleStructuredDto
    {
        public string Status { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_responder(request, cancellationToken));
        }
    }
}
