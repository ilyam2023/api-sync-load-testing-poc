using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace SourceApi.Fake;

/// <summary>
/// Server capacity as the strategy describes it: a shared pool of slots, a session that runs
/// its requests one at a time ("REST API is a single thread"), and a response time that is
/// service time plus queueing. A request cancelled by the client keeps its slot until the
/// server finishes it, exactly like a real server that never learns about the cancellation.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "SemaphoreSlim without AvailableWaitHandle holds no unmanaged state; a reset model may still serve in-flight requests.")]
internal sealed class CapacityModel(FakeApiOptions options)
{
    private readonly SemaphoreSlim _pool = new(options.Capacity, options.Capacity);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _sessions = new();

    /// <returns><c>false</c> when the request did not finish within the server timeout.</returns>
    public async Task<bool> ExecuteAsync(string? session, TimeSpan serviceTime)
    {
        var deadline = DateTimeOffset.UtcNow + options.ServerTimeout;

        var sessionGate = session is null ? null : _sessions.GetOrAdd(session, _ => new SemaphoreSlim(1, 1));
        if (sessionGate is not null && !await sessionGate.WaitAsync(Remaining(deadline)))
        {
            return false;
        }

        try
        {
            if (!await _pool.WaitAsync(Remaining(deadline)))
            {
                return false;
            }

            try
            {
                var remaining = Remaining(deadline);
                if (serviceTime > remaining)
                {
                    await Task.Delay(remaining);
                    return false;
                }

                await Task.Delay(serviceTime);
                return true;
            }
            finally
            {
                _pool.Release();
            }
        }
        finally
        {
            sessionGate?.Release();
        }
    }

    public Task HoldUntilTimeoutAsync() => Task.Delay(options.ServerTimeout);

    private static TimeSpan Remaining(DateTimeOffset deadline)
    {
        var left = deadline - DateTimeOffset.UtcNow;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }
}
