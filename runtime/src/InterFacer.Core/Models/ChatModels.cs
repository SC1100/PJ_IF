namespace InterFacer.Core.Models;

public enum LlmStageRole
{
    DefaultChat = 0,
    Stage0Context = 1,
    Stage1Analyzer = 2,
    Stage2Reasoner = 3,
    Stage1FactCollection = 4
}

public sealed record LlmChatMessage(string Role, string Content)
{
    public static LlmChatMessage System(string content) => new("system", content);
    public static LlmChatMessage User(string content) => new("user", content);
    public static LlmChatMessage Assistant(string content) => new("assistant", content);
}

public sealed class LlmCompletionRequest
{
    public LlmStageRole StageRole { get; init; } = LlmStageRole.DefaultChat;
    public IReadOnlyList<LlmChatMessage> Messages { get; init; } = Array.Empty<LlmChatMessage>();
    public bool RequireJsonObject { get; init; }
    public int? MaxRepairRetries { get; init; }
    public string? SessionId { get; init; }
    public int? TurnNumber { get; init; }
}

public sealed record LlmCompletionResult
{
    public string RawContent { get; init; } = string.Empty;
    public string CleanedContent { get; init; } = string.Empty;
    public string? ExtractedThinking { get; init; }
    public long ElapsedMs { get; init; }
    public int? PromptTokens { get; init; }
    public int? CompletionTokens { get; init; }
    public int RepairAttemptsUsed { get; init; }
}

public sealed record ChatTurnResponse
{
    public string AssistantMessage { get; init; } = string.Empty;
    public string SessionId { get; init; } = string.Empty;
    public string StateLabel { get; init; } = string.Empty;
    public long ElapsedMs { get; init; }
    public string? ExtractedThinking { get; init; }
    public int? PromptTokens { get; init; }
    public int? CompletionTokens { get; init; }
}

public sealed class LlmStructuredOutputException : Exception
{
    public string LastRawOutput { get; }
    public string LastValidationError { get; }
    public int AttemptsMade { get; }

    public LlmStructuredOutputException(
        string message,
        string lastRawOutput,
        string lastValidationError,
        int attemptsMade,
        Exception? innerException = null)
        : base(message, innerException)
    {
        LastRawOutput = lastRawOutput;
        LastValidationError = lastValidationError;
        AttemptsMade = attemptsMade;
    }
}
