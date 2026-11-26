using InterFacer.Core.Models;

namespace InterFacer.Core.Abstractions;

public interface ILlmClient
{
    Task<LlmCompletionResult> CompleteAsync(
        LlmCompletionRequest request,
        CancellationToken ct = default);

    Task<(T Parsed, LlmCompletionResult Raw)> CompleteStructuredAsync<T>(
        LlmCompletionRequest request,
        Func<T, string?>? customValidator = null,
        CancellationToken ct = default);
}
