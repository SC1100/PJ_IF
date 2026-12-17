using System.Collections.Concurrent;

namespace InterFacer.Api.Services;

/// <summary>
/// 동일 sessionId에 대한 동시 턴 실행·삭제 요청을 직렬화하여
/// JSON/SQLite 세션 파일 경합 및 시트 덮어쓰기를 방지한다.
/// </summary>
public sealed class SessionExecutionLock
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);

    public async Task<IDisposable> AcquireAsync(string sessionId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        var semaphore = _locks.GetOrAdd(sessionId.Trim(), _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync(ct);
        return new Releaser(semaphore);
    }

    private sealed class Releaser : IDisposable
    {
        private readonly SemaphoreSlim _semaphore;
        private int _disposed;

        public Releaser(SemaphoreSlim semaphore)
        {
            _semaphore = semaphore;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _semaphore.Release();
            }
        }
    }
}
