using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using InterFacer.Api.Bootstrap;
using InterFacer.Api.Contracts;
using InterFacer.Api.Options;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace InterFacer.Api.Tests;

public sealed class WebApiEndpointsTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private string _tempSessionDir = string.Empty;
    private WebApplication? _app;
    private HttpClient? _client;
    private StubLlmClient _stubLlm = new();

    public async Task InitializeAsync()
    {
        _tempSessionDir = Path.Combine(Path.GetTempPath(), $"interfacer_api_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempSessionDir);

        _stubLlm = new StubLlmClient();

        var settings = new InterFacerSettings
        {
            Llm = new LlmSettings
            {
                Default = new LlmEndpointProfile
                {
                    ProviderType = "OpenAiCompatible",
                    BaseUrl = "http://localhost:11434/v1",
                    ModelName = "test-stub-model",
                    ApiKey = ""
                }
            },
            Storage = new StorageSettings
            {
                Provider = "Json",
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = _tempSessionDir
            },
            Diagnostics = new DiagnosticsSettings
            {
                Enabled = false,
                LaunchInspectorWindow = false,
                LaunchSheetWindow = false
            }
        };

        var builder = WebApplication.CreateBuilder(Array.Empty<string>());
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var (_, webApiOptions, pathResolver) = builder.Services.AddInterFacerWebServices(
            builder.Configuration,
            settingsOverride: settings,
            webApiOptionsOverride: new WebApiOptions
            {
                TurnTimeoutSeconds = 30,
                ExposeDetailedErrors = true
            });

        builder.Services.Replace(ServiceDescriptor.Singleton<ILlmClient>(_stubLlm));

        _app = builder.Build();
        _app.UseInterFacerWebPipeline(webApiOptions, pathResolver);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        _client = new HttpClient { BaseAddress = new Uri(addresses.Addresses.First()) };
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (Directory.Exists(_tempSessionDir))
        {
            try
            {
                Directory.Delete(_tempSessionDir, recursive: true);
            }
            catch
            {
                // ignore cleanup contention
            }
        }
    }

    [Fact]
    public async Task Health_And_Contracts_Return_Dynamic_Policy_Metadata()
    {
        var health = await _client!.GetFromJsonAsync<HealthResponseDto>("/api/health", JsonOptions);
        Assert.NotNull(health);
        Assert.Equal("ok", health!.Status);
        Assert.True(health.LlmConfigured);
        Assert.True(health.ContractCount >= 1);
        Assert.True(health.TotalVersionCount >= 4);

        var contracts = await _client!.GetFromJsonAsync<List<ContractSummaryDto>>("/api/contracts", JsonOptions);
        Assert.NotNull(contracts);
        var kb = Assert.Single(contracts!, c => c.ContractGroupId == "kb_insurer::kb_personal_silson");
        Assert.Equal("KB개인실손의료비보험", kb.DisplayName);
        Assert.True(kb.Versions.Count >= 4);
        Assert.NotEmpty(kb.SupportedRangeText);
    }

    [Fact]
    public async Task Session_Lifecycle_Create_List_Get_Delete_Works()
    {
        var createResp = await _client!.PostAsync("/api/sessions", content: null);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);

        var created = await createResp.Content.ReadFromJsonAsync<CreateSessionResponseDto>(JsonOptions);
        Assert.NotNull(created);
        Assert.StartsWith("sess_", created!.SessionId);
        Assert.Equal("Opening", created.StateLabel);
        Assert.NotEmpty(created.OpeningMessage);

        var list = await _client.GetFromJsonAsync<List<SessionListItemDto>>("/api/sessions?limit=10", JsonOptions);
        Assert.NotNull(list);
        Assert.Contains(list!, s => s.SessionId == created.SessionId);

        var detail = await _client.GetFromJsonAsync<SessionDetailDto>($"/api/sessions/{created.SessionId}", JsonOptions);
        Assert.NotNull(detail);
        Assert.Equal(created.SessionId, detail!.SessionId);
        Assert.Empty(detail.Messages);

        var deleteResp = await _client.DeleteAsync($"/api/sessions/{created.SessionId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);

        var notFoundResp = await _client.GetAsync($"/api/sessions/{created.SessionId}");
        Assert.Equal(HttpStatusCode.NotFound, notFoundResp.StatusCode);
    }

    [Fact]
    public async Task Sync_Turn_Validates_Input_And_Persists_History()
    {
        var created = await (await _client!.PostAsync("/api/sessions", null))
            .Content.ReadFromJsonAsync<CreateSessionResponseDto>(JsonOptions);

        // 빈 메시지 -> 400
        var emptyResp = await _client.PostAsJsonAsync(
            $"/api/sessions/{created!.SessionId}/turns",
            new SendTurnRequestDto("   "));
        Assert.Equal(HttpStatusCode.BadRequest, emptyResp.StatusCode);

        // 없는 세션 -> 404
        var missingResp = await _client.PostAsJsonAsync(
            "/api/sessions/sess_nonexistent_000/turns",
            new SendTurnRequestDto("병원 다녀왔어요"));
        Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);

        // 정상 Stage 0 턴
        var turnResp = await _client.PostAsJsonAsync(
            $"/api/sessions/{created.SessionId}/turns",
            new SendTurnRequestDto("어제 병원 다녀왔는데 청구가 될까요?"));
        Assert.Equal(HttpStatusCode.OK, turnResp.StatusCode);

        var turnResult = await turnResp.Content.ReadFromJsonAsync<TurnResultDto>(JsonOptions);
        Assert.NotNull(turnResult);
        Assert.Equal(created.SessionId, turnResult!.SessionId);
        Assert.Equal(1, turnResult.TurnNumber);
        Assert.Equal("ContextGathering", turnResult.ResponseKind);
        Assert.Contains("보험 상품", turnResult.BodyMarkdown);
        Assert.Equal("병원 진료비 청구 가능 여부 확인", turnResult.SheetSnapshot.UserGoal);

        // 새로고침 복원 검증
        var detail = await _client.GetFromJsonAsync<SessionDetailDto>($"/api/sessions/{created.SessionId}", JsonOptions);
        Assert.NotNull(detail);
        Assert.Equal(2, detail!.Messages.Count);
        Assert.Equal("user", detail.Messages[0].Role);
        Assert.Equal("assistant", detail.Messages[1].Role);
        Assert.Equal("ContextGathering", detail.Messages[1].ResponseKind);
    }

    [Fact]
    public async Task Stream_Turn_Emits_Progress_And_Result_Events()
    {
        var created = await (await _client!.PostAsync("/api/sessions", null))
            .Content.ReadFromJsonAsync<CreateSessionResponseDto>(JsonOptions);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{created!.SessionId}/turns/stream")
        {
            Content = JsonContent.Create(new SendTurnRequestDto("병원에서 검사 받았는데 청구 가능한가요?"))
        };

        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        var rawStream = await response.Content.ReadAsStringAsync();
        var events = ParseSseEvents(rawStream);

        Assert.Contains(events, e => e.Event == "progress");
        var resultEvent = Assert.Single(events, e => e.Event == "result");
        Assert.DoesNotContain(events, e => e.Event == "error");

        var parsedResult = JsonSerializer.Deserialize<TurnResultDto>(resultEvent.Data, JsonOptions);
        Assert.NotNull(parsedResult);
        Assert.Equal(created.SessionId, parsedResult!.SessionId);
        Assert.Equal(1, parsedResult.TurnNumber);
    }

    [Fact]
    public async Task Concurrent_Turns_On_Same_Session_Are_Serialized_Without_Data_Loss()
    {
        _stubLlm.ArtificialDelayMs = 120;
        var created = await (await _client!.PostAsync("/api/sessions", null))
            .Content.ReadFromJsonAsync<CreateSessionResponseDto>(JsonOptions);

        var t1 = _client.PostAsJsonAsync(
            $"/api/sessions/{created!.SessionId}/turns",
            new SendTurnRequestDto("첫 번째 질문입니다"));
        var t2 = _client.PostAsJsonAsync(
            $"/api/sessions/{created.SessionId}/turns",
            new SendTurnRequestDto("두 번째 질문입니다"));

        var responses = await Task.WhenAll(t1, t2);
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, _stubLlm.MaxObservedConcurrency);

        var results = new[]
        {
            (await responses[0].Content.ReadFromJsonAsync<TurnResultDto>(JsonOptions))!,
            (await responses[1].Content.ReadFromJsonAsync<TurnResultDto>(JsonOptions))!
        };

        var turnNumbers = results.Select(r => r.TurnNumber).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { 1, 2 }, turnNumbers);

        var detail = await _client.GetFromJsonAsync<SessionDetailDto>($"/api/sessions/{created.SessionId}", JsonOptions);
        Assert.Equal(4, detail!.Messages.Count);
    }

    private static List<(string Event, string Data)> ParseSseEvents(string raw)
    {
        var results = new List<(string, string)>();
        var blocks = raw.Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        foreach (var block in blocks)
        {
            string? evt = null;
            string? data = null;
            foreach (var line in block.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("event:", StringComparison.Ordinal))
                {
                    evt = line["event:".Length..].Trim();
                }
                else if (line.StartsWith("data:", StringComparison.Ordinal))
                {
                    data = line["data:".Length..].Trim();
                }
            }

            if (evt is not null && data is not null)
            {
                results.Add((evt, data));
            }
        }

        return results;
    }

    private sealed class StubLlmClient : ILlmClient
    {
        private int _activeCalls;
        public int MaxObservedConcurrency { get; private set; }
        public int ArtificialDelayMs { get; set; }

        public Task<LlmCompletionResult> CompleteAsync(LlmCompletionRequest request, CancellationToken ct = default)
        {
            throw new NotImplementedException();
        }

        public async Task<(T Parsed, LlmCompletionResult Raw)> CompleteStructuredAsync<T>(
            LlmCompletionRequest request,
            Func<T, string?>? validator = null,
            CancellationToken ct = default)
        {
            var current = Interlocked.Increment(ref _activeCalls);
            lock (this)
            {
                if (current > MaxObservedConcurrency)
                {
                    MaxObservedConcurrency = current;
                }
            }

            try
            {
                if (ArtificialDelayMs > 0)
                {
                    await Task.Delay(ArtificialDelayMs, ct);
                }

                if (typeof(T) == typeof(Stage0ContextResponseDto))
                {
                    var dto = new Stage0ContextResponseDto
                    {
                        DetectedGoalSummary = "병원 진료비 청구 가능 여부 확인",
                        SituationSummary = "병원 방문 후 청구 가능 여부 문의",
                        ResponseMessage = "어떤 보험 상품에 가입되어 있으신지 알려주시면 약관을 바로 확인해 드릴게요."
                    };
                    var raw = new LlmCompletionResult
                    {
                        ElapsedMs = ArtificialDelayMs + 5,
                        PromptTokens = 120,
                        CompletionTokens = 45
                    };
                    return ((T)(object)dto, raw);
                }

                throw new NotSupportedException($"StubLlmClient does not support {typeof(T).Name}");
            }
            finally
            {
                Interlocked.Decrement(ref _activeCalls);
            }
        }
    }
}
