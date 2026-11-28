using System.Globalization;

namespace SourceApi.LoadTests;

/// <param name="Target">API base URL. <c>null</c> runs against an in-process fake (rehearsal).</param>
internal sealed record LoadSettings(Uri? Target, int[] Steps, TimeSpan StepDuration, TimeSpan Pause, TimeSpan WarmUp, int FakeCapacity, string ReportFolder, bool Watchdog)
{
    public static LoadSettings Parse(string[] args)
    {
        string? Arg(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

        return new LoadSettings(
            Target: Arg("--target") is { } url ? new Uri(url.EndsWith('/') ? url : url + "/") : null,
            Steps: (Arg("--steps") ?? "1,2,4,8,16,32").Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray(),
            StepDuration: TimeSpan.FromSeconds(int.Parse(Arg("--step-seconds") ?? "20", CultureInfo.InvariantCulture)),
            Pause: TimeSpan.FromSeconds(3),
            WarmUp: TimeSpan.FromSeconds(5),
            FakeCapacity: int.Parse(Arg("--capacity") ?? "12", CultureInfo.InvariantCulture),
            ReportFolder: Arg("--report") ?? Path.Combine("reports", "nbomber"),
            Watchdog: !args.Contains("--no-watchdog"));
    }

    public void Validate()
    {
        if (Target is not null && !Watchdog)
        {
            throw new ArgumentException("--no-watchdog is allowed only against the fake.");
        }
    }

    public TimeSpan StepStart(int step) => (StepDuration + Pause) * step;

    public TimeSpan Total => StepStart(Steps.Length);
}
