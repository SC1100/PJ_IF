using InterFacer.Core.Models;

namespace InterFacer.Core.Abstractions;

/// <summary>
/// 채팅 세션 처리 경계 인터페이스.
/// 1단계에서는 BasicChatSessionService가 구현하고,
/// 3단계에서는 CLI 변경 없이 TurnOrchestrator 기반 ConsultationSessionService로 교체됩니다.
/// </summary>
public interface IChatSessionService
{
    string SessionId { get; }
    string StateLabel { get; }
    string GetOpeningMessage();
    Task<ChatTurnResponse> ProcessTurnAsync(string userMessage, CancellationToken ct = default);
    Task<ChatTurnResponse> ProcessTurnAsync(string userMessage, IProgress<string>? progress, CancellationToken ct = default)
        => ProcessTurnAsync(userMessage, ct);
    void ResetSession();
}
