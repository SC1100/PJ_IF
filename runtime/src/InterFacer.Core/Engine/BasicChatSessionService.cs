using System.Diagnostics;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;

namespace InterFacer.Core.Engine;

/// <summary>
/// 1단계 기본 멀티턴 채팅 세션 서비스.
/// 외부 시스템 프롬프트 파일과 최근 대화 히스토리를 유지하며 ILlmClient와 통신하고,
/// 모든 처리 단계를 IDiagnosticSink에 실시간 기록합니다.
/// </summary>
public sealed class BasicChatSessionService : IChatSessionService
{
    private readonly ILlmClient _llmClient;
    private readonly IPromptProvider _promptProvider;
    private readonly InterFacerSettings _settings;
    private readonly IDiagnosticSink _diagnosticSink;
    private readonly List<LlmChatMessage> _history = new();
    private int _turnCounter;

    public string SessionId { get; private set; }
    public string StateLabel => "BasicChat";

    public BasicChatSessionService(
        ILlmClient llmClient,
        IPromptProvider promptProvider,
        InterFacerSettings settings,
        IDiagnosticSink? diagnosticSink = null)
    {
        _llmClient = llmClient ?? throw new ArgumentNullException(nameof(llmClient));
        _promptProvider = promptProvider ?? throw new ArgumentNullException(nameof(promptProvider));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _diagnosticSink = diagnosticSink ?? NullDiagnosticSink.Instance;
        SessionId = GenerateSessionId();
    }

    public string GetOpeningMessage()
    {
        return "안녕하세요! InterFacer 1단계 기본 멀티턴 채팅 모드입니다. 자유롭게 대화를 입력해 주세요.";
    }

    public async Task<ChatTurnResponse> ProcessTurnAsync(string userMessage, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userMessage))
        {
            throw new ArgumentException("사용자 입력이 비어 있습니다.", nameof(userMessage));
        }

        var turnNumber = ++_turnCounter;
        var turnStopwatch = Stopwatch.StartNew();
        var trimmedUserMessage = userMessage.Trim();

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = SessionId,
            TurnNumber = turnNumber,
            Stage = "Input",
            EventType = "UserInputReceived",
            Severity = DiagnosticSeverity.Step,
            Summary = $"사용자 입력 수신 ({trimmedUserMessage.Length}자)",
            DetailText = trimmedUserMessage
        });

        var requestMessages = BuildRequestMessages(trimmedUserMessage, turnNumber);

        var completion = await _llmClient.CompleteAsync(
            new LlmCompletionRequest
            {
                StageRole = LlmStageRole.DefaultChat,
                Messages = requestMessages,
                RequireJsonObject = false,
                SessionId = SessionId,
                TurnNumber = turnNumber
            },
            ct);

        var assistantText = string.IsNullOrWhiteSpace(completion.CleanedContent)
            ? completion.RawContent
            : completion.CleanedContent;

        _history.Add(LlmChatMessage.User(trimmedUserMessage));
        _history.Add(LlmChatMessage.Assistant(assistantText));
        turnStopwatch.Stop();

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = SessionId,
            TurnNumber = turnNumber,
            Stage = "Pipeline",
            EventType = "TurnCompleted",
            Severity = DiagnosticSeverity.Metric,
            Summary = $"턴 처리 완료 (총 {turnStopwatch.ElapsedMilliseconds}ms, 응답 {assistantText.Length}자)",
            Metrics = new Dictionary<string, string>
            {
                ["State"] = StateLabel,
                ["TotalTurnMs"] = $"{turnStopwatch.ElapsedMilliseconds}ms",
                ["LlmElapsedMs"] = $"{completion.ElapsedMs}ms",
                ["PromptTokens"] = completion.PromptTokens?.ToString() ?? "-",
                ["CompletionTokens"] = completion.CompletionTokens?.ToString() ?? "-",
                ["StoredHistoryMessages"] = _history.Count.ToString()
            },
            DetailText = DiagnosticEventFormatter.TruncatePreview(assistantText, 300)
        });

        return new ChatTurnResponse
        {
            AssistantMessage = assistantText,
            SessionId = SessionId,
            StateLabel = StateLabel,
            ElapsedMs = completion.ElapsedMs,
            ExtractedThinking = completion.ExtractedThinking,
            PromptTokens = completion.PromptTokens,
            CompletionTokens = completion.CompletionTokens
        };
    }

    public void ResetSession()
    {
        var previousSessionId = SessionId;
        var clearedMessages = _history.Count;
        _history.Clear();
        _turnCounter = 0;
        SessionId = GenerateSessionId();

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = SessionId,
            Stage = "Session",
            EventType = "SessionReset",
            Severity = DiagnosticSeverity.Info,
            Summary = $"세션 초기화 완료 (이전 메시지 {clearedMessages}개 삭제)",
            Metrics = new Dictionary<string, string>
            {
                ["PreviousSessionId"] = previousSessionId,
                ["NewSessionId"] = SessionId
            }
        });
    }

    private IReadOnlyList<LlmChatMessage> BuildRequestMessages(string currentUserMessage, int turnNumber)
    {
        var messages = new List<LlmChatMessage>();
        var systemPromptLoaded = false;

        var promptPath = _settings.Llm.Default.SystemPromptPath;
        if (!string.IsNullOrWhiteSpace(promptPath))
        {
            var systemPrompt = _promptProvider.LoadPrompt(promptPath);
            if (!string.IsNullOrWhiteSpace(systemPrompt))
            {
                messages.Add(LlmChatMessage.System(systemPrompt));
                systemPromptLoaded = true;

                _diagnosticSink.Emit(new DiagnosticEvent
                {
                    SessionId = SessionId,
                    TurnNumber = turnNumber,
                    Stage = "Prompt",
                    EventType = "PromptLoaded",
                    Severity = DiagnosticSeverity.Step,
                    Summary = $"외부 시스템 프롬프트 로드 ({systemPrompt.Length}자)",
                    Metrics = new Dictionary<string, string>
                    {
                        ["Path"] = promptPath,
                        ["CharLength"] = systemPrompt.Length.ToString()
                    }
                });
            }
        }

        var maxTurns = _settings.Engine.RecentHistoryWindowTurns;
        var historySlice = _history.AsEnumerable();
        var droppedMessages = 0;
        if (maxTurns > 0)
        {
            var maxMessages = maxTurns * 2;
            if (_history.Count > maxMessages)
            {
                droppedMessages = _history.Count - maxMessages;
                historySlice = _history.Skip(droppedMessages);
            }
        }

        var includedHistory = historySlice.ToList();
        messages.AddRange(includedHistory);
        messages.Add(LlmChatMessage.User(currentUserMessage));

        _diagnosticSink.Emit(new DiagnosticEvent
        {
            SessionId = SessionId,
            TurnNumber = turnNumber,
            Stage = "History",
            EventType = "HistoryPrepared",
            Severity = DiagnosticSeverity.Step,
            Summary = $"컨텍스트 메시지 조립 완료 (총 {messages.Count}개 메시지)",
            Metrics = new Dictionary<string, string>
            {
                ["SystemPrompt"] = systemPromptLoaded ? "포함" : "없음",
                ["IncludedHistoryMessages"] = includedHistory.Count.ToString(),
                ["DroppedHistoryMessages"] = droppedMessages.ToString(),
                ["WindowLimitTurns"] = maxTurns > 0 ? maxTurns.ToString() : "무제한"
            }
        });

        return messages;
    }

    private static string GenerateSessionId()
    {
        return $"sess_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}";
    }
}
