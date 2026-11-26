using InterFacer.Core.Abstractions;
using InterFacer.Core.Engine;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using Xunit;

namespace InterFacer.Core.Tests;

public sealed class BasicChatSessionServiceTests
{
    [Fact]
    public async Task ProcessTurnAsync_MaintainsSlidingWindowHistory_AndInjectsExternalSystemPrompt()
    {
        var capturedRequests = new List<LlmCompletionRequest>();
        var fakeLlm = new FakeLlmClient(req =>
        {
            capturedRequests.Add(req);
            return new LlmCompletionResult
            {
                RawContent = $"응답#{capturedRequests.Count}",
                CleanedContent = $"응답#{capturedRequests.Count}",
                ElapsedMs = 15
            };
        });

        var fakePrompts = new FakePromptProvider("외부 시스템 프롬프트 내용");
        var settings = new InterFacerSettings
        {
            Llm = new LlmSettings
            {
                Default = new LlmEndpointProfile
                {
                    SystemPromptPath = "data/prompts/chat_default.md"
                }
            },
            Engine = new EngineSettings
            {
                RecentHistoryWindowTurns = 2
            }
        };

        var service = new BasicChatSessionService(fakeLlm, fakePrompts, settings);
        var originalSessionId = service.SessionId;

        await service.ProcessTurnAsync("첫 번째 질문");
        await service.ProcessTurnAsync("두 번째 질문");
        await service.ProcessTurnAsync("세 번째 질문");

        // 3번째 요청 시: system(1) + 직전 2턴(4) + 현재 질문(1) = 총 6개 메시지
        var thirdMessages = capturedRequests[2].Messages;
        Assert.Equal(6, thirdMessages.Count);
        Assert.Equal("system", thirdMessages[0].Role);
        Assert.Equal("외부 시스템 프롬프트 내용", thirdMessages[0].Content);
        Assert.Equal("첫 번째 질문", thirdMessages[1].Content);
        Assert.Equal("세 번째 질문", thirdMessages[5].Content);

        // 4번째 요청 시: 첫 번째 턴은 윈도우 밖으로 밀려나야 함
        await service.ProcessTurnAsync("네 번째 질문");
        var fourthMessages = capturedRequests[3].Messages;
        Assert.Equal(6, fourthMessages.Count);
        Assert.Equal("두 번째 질문", fourthMessages[1].Content);
        Assert.Equal("네 번째 질문", fourthMessages[5].Content);

        // ResetSession 시 이력 초기화 및 새 세션 ID 발급
        service.ResetSession();
        Assert.NotEqual(originalSessionId, service.SessionId);

        await service.ProcessTurnAsync("리셋 후 첫 질문");
        var afterResetMessages = capturedRequests[4].Messages;
        Assert.Equal(2, afterResetMessages.Count);
        Assert.Equal("리셋 후 첫 질문", afterResetMessages[1].Content);
    }

    private sealed class FakePromptProvider(string content) : IPromptProvider
    {
        public string LoadPrompt(string relativeOrAbsolutePath) => content;
    }

    private sealed class FakeLlmClient(Func<LlmCompletionRequest, LlmCompletionResult> handler) : ILlmClient
    {
        public Task<LlmCompletionResult> CompleteAsync(LlmCompletionRequest request, CancellationToken ct = default)
            => Task.FromResult(handler(request));

        public Task<(T Parsed, LlmCompletionResult Raw)> CompleteStructuredAsync<T>(
            LlmCompletionRequest request,
            Func<T, string?>? customValidator = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
