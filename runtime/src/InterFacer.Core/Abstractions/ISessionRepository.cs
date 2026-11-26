using InterFacer.Core.Models;

namespace InterFacer.Core.Abstractions;

public interface ISessionRepository
{
    Task SaveAsync(ConsultationSheet sheet, CancellationToken ct = default);
    Task<ConsultationSheet?> LoadAsync(string sessionId, CancellationToken ct = default);
    Task<IReadOnlyList<SessionSummary>> ListRecentAsync(int maxCount = 20, CancellationToken ct = default);
    Task<bool> DeleteAsync(string sessionId, CancellationToken ct = default);
}
