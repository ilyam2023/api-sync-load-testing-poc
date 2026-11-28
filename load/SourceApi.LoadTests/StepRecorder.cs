using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace SourceApi.LoadTests;

/// <summary>
/// Per-step throughput and latency: the capacity curve X(C) that the Capacity Report needs.
/// NBomber reports the run as a whole; this splits it by KeepConstant step and drops each step's warm-up.
/// </summary>
internal sealed class StepRecorder(LoadSettings settings)
{
    private readonly ConcurrentQueue<Sample> _samples = new();
    private long _origin;

    public TimeSpan Now => _origin == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(Volatile.Read(ref _origin));

    public void Start() => Interlocked.CompareExchange(ref _origin, Stopwatch.GetTimestamp(), 0);

    public void Record(string kind, TimeSpan startedAt, TimeSpan latency, bool ok) =>
        _samples.Enqueue(new Sample(kind, startedAt, latency, ok));

    public IReadOnlyList<StepResult> Summarize()
    {
        var results = new List<StepResult>();
        for (var i = 0; i < settings.Steps.Length; i++)
        {
            var from = settings.StepStart(i) + settings.WarmUp;
            var to = settings.StepStart(i) + settings.StepDuration;
            var window = _samples.Where(s => s.StartedAt >= from && s.StartedAt < to).ToList();
            var work = window.Where(s => s.Kind == LoadScenarios.ById).ToList();
            if (work.Count == 0)
            {
                break;
            }

            var control = window.Where(s => s.Kind == LoadScenarios.Control).Select(s => s.Latency).ToList();
            results.Add(new StepResult(
                settings.Steps[i],
                work.Count / (to - from).TotalSeconds,
                Percentile(work.Select(s => s.Latency), 0.50),
                Percentile(work.Select(s => s.Latency), 0.95),
                control.Count == 0 ? null : Percentile(control, 0.95),
                work.Count(s => !s.Ok)));
        }

        return results;
    }

    /// <summary>The first step after which doubling concurrency adds less than 10 % throughput.</summary>
    public static int? SaturationPoint(IReadOnlyList<StepResult> steps) =>
        steps.Zip(steps.Skip(1)).FirstOrDefault(p => p.Second.Throughput < p.First.Throughput * 1.10).First?.Concurrency;

    public static string ToMarkdown(IReadOnlyList<StepResult> steps, string title)
    {
        var md = new StringBuilder().Append("# ").AppendLine(title).AppendLine();
        md.AppendLine("| Concurrency | Throughput, req/s | p50, ms | p95, ms | Control p95, ms | Errors |");
        md.AppendLine("|---:|---:|---:|---:|---:|---:|");
        foreach (var s in steps)
        {
            md.AppendLine(CultureInfo.InvariantCulture,
                $"| {s.Concurrency} | {s.Throughput:F2} | {s.P50.TotalMilliseconds:F0} | {s.P95.TotalMilliseconds:F0} | {s.ControlP95?.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) ?? "-"} | {s.Errors} |");
        }

        md.AppendLine().AppendLine(SaturationPoint(steps) is { } c
            ? $"Saturation point: {c} concurrent requests (doubling adds less than 10 % throughput)."
            : "No saturation within the measured steps.");
        return md.ToString();
    }

    private static TimeSpan Percentile(IEnumerable<TimeSpan> values, double p)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? TimeSpan.Zero : sorted[(int)Math.Min(sorted.Count - 1, Math.Ceiling(p * sorted.Count) - 1)];
    }

    private readonly record struct Sample(string Kind, TimeSpan StartedAt, TimeSpan Latency, bool Ok);
}

internal sealed record StepResult(int Concurrency, double Throughput, TimeSpan P50, TimeSpan P95, TimeSpan? ControlP95, int Errors);
