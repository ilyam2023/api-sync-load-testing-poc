using System.Collections.Concurrent;

namespace SourceApi.LoadTests;

/// <summary>
/// Abort criteria: any timeout or 5xx, p95 above 3x the single-request baseline,
/// or the control request 2x slower than its baseline. Rehearsed on the fake before it guards a real environment.
/// </summary>
internal sealed class Watchdog
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(30);

    private readonly ConcurrentQueue<(TimeSpan At, TimeSpan Latency)> _recent = new();
    private readonly ConcurrentBag<TimeSpan> _controlSamples = [];
    private TimeSpan? _baselineP95;
    private TimeSpan? _controlBaseline;

    public Watchdog(bool enabled) => Enabled = enabled;

    /// <summary>Off only for fake rehearsals that need the full curve; never against a real API.</summary>
    public bool Enabled { get; }

    public string? Verdict { get; private set; }

    public void SetBaseline(TimeSpan p95) => _baselineP95 ??= p95;

    /// <summary>Control samples from the single-request step; the median becomes the control baseline.</summary>
    public void AddControlBaseline(TimeSpan latency) => _controlSamples.Add(latency);

    public string? ObserveWork(TimeSpan now, TimeSpan latency, bool ok)
    {
        if (!ok)
        {
            return Trip("a by-ID request failed (timeout or 5xx)");
        }

        _recent.Enqueue((now, latency));
        while (_recent.TryPeek(out var oldest) && now - oldest.At > Window)
        {
            _recent.TryDequeue(out _);
        }

        if (_baselineP95 is { } baseline && _recent.Count >= 20)
        {
            var sorted = _recent.Select(r => r.Latency).Order().ToList();
            var p95 = sorted[(int)(sorted.Count * 0.95) - 1];
            if (p95 > baseline * 3)
            {
                return Trip($"rolling p95 {p95.TotalMilliseconds:F0} ms is more than 3x the baseline {baseline.TotalMilliseconds:F0} ms");
            }
        }

        return null;
    }

    public string? ObserveControl(TimeSpan latency, bool ok)
    {
        if (!ok)
        {
            return Trip("the control request failed");
        }

        if (_controlBaseline is null)
        {
            if (_controlSamples.Count < 3)
            {
                return null;
            }

            var sorted = _controlSamples.Order().ToList();
            _controlBaseline = sorted[sorted.Count / 2];
        }

        return latency > _controlBaseline * 2
            ? Trip($"control request {latency.TotalMilliseconds:F0} ms is more than 2x its baseline {_controlBaseline.Value.TotalMilliseconds:F0} ms")
            : null;
    }

    private string? Trip(string reason)
    {
        Verdict ??= reason;
        return Enabled ? Verdict : null;
    }
}
