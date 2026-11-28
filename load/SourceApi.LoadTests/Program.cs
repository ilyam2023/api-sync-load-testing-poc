using NBomber.Contracts.Stats;
using NBomber.CSharp;
using SourceApi.Fake;
using SourceApi.LoadTests;

// E2 "by-ID reads: saturation point". Without --target it is the rehearsal on the in-process fake
// to run before every window on a real test environment; with --target it measures a real API.
//   dotnet run -c Release --project load/SourceApi.LoadTests
//   dotnet run -c Release --project load/SourceApi.LoadTests -- --target https://<test-environment>/api/ --steps 1,2,4,8,16
//   dotnet run -c Release --project load/SourceApi.LoadTests -- --no-watchdog   (fake only: full curve past the abort criteria)
var settings = LoadSettings.Parse(args);
settings.Validate();

await using var fake = settings.Target is null
    ? await FakeSourceApi.StartAsync(FakeApiOptions.RealisticTimings(settings.FakeCapacity))
    : null;

const int idCount = 6_000;
fake?.Data.Generate("Customer", columns: 60, Enumerable.Range(1, idCount));
var target = settings.Target ?? fake!.BaseAddress;

// Cookie-less, as the sync reads by ID; enough connections that no request waits on the client side.
using var client = new HttpClient(new SocketsHttpHandler
{
    UseCookies = false,
    MaxConnectionsPerServer = settings.Steps.Max() + 4,
    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
})
{
    BaseAddress = target,
    Timeout = TimeSpan.FromSeconds(60),
};
client.DefaultRequestHeaders.Add("X-Api-User", Environment.GetEnvironmentVariable("SOURCE_API_USER") ?? "poc");
client.DefaultRequestHeaders.Add("X-Api-Key", Environment.GetEnvironmentVariable("SOURCE_API_KEY") ?? "poc");

// Shuffled IDs, so consecutive requests do not hit a warm cache.
var ids = Enumerable.Range(1, idCount).OrderBy(_ => Random.Shared.Next()).ToArray();
var recorder = new StepRecorder(settings);
var watchdog = new Watchdog(settings.Watchdog);
var scenarios = new LoadScenarios(settings, client, ids, recorder, watchdog);

var title = fake is null ? $"E2 by-ID saturation, {target.Host}" : $"E2 by-ID saturation, rehearsal on the fake (capacity {settings.FakeCapacity}, {fake.Options.ServiceTime.TotalMilliseconds:F0} ms)";
NBomberRunner
    .RegisterScenarios(scenarios.ByIdScenario(), scenarios.ControlScenario())
    .WithTestSuite("Source API capacity")
    .WithTestName(title)
    .WithReportFolder(settings.ReportFolder)
    .WithReportFileName("e2-by-id")
    .WithReportFormats(ReportFormat.Html, ReportFormat.Md)
    .Run();

var steps = recorder.Summarize();
var markdown = StepRecorder.ToMarkdown(steps, title)
    + (watchdog.Verdict, watchdog.Enabled) switch
    {
        (null, _) => "\nAbort criteria were not reached.\n",
        ({ } verdict, true) => $"\nStopped by the watchdog: {verdict}.\n",
        ({ } verdict, false) => $"\nAbort criteria reached (watchdog off, fake only): {verdict}.\n",
    };

Directory.CreateDirectory(settings.ReportFolder);
await File.WriteAllTextAsync(Path.Combine(settings.ReportFolder, "e2-capacity-steps.md"), markdown);
Console.WriteLine(markdown);
