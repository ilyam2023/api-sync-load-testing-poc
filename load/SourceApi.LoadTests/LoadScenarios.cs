using System.Diagnostics;
using System.Net;
using System.Text;
using NBomber.Contracts;
using NBomber.CSharp;

namespace SourceApi.LoadTests;

/// <summary>
/// E2, saturation of by-ID reads: closed-model KeepConstant steps of by-ID reads
/// without the cookie, plus an open-model control request every 2 s that stands for an interactive user of the API.
/// </summary>
internal sealed class LoadScenarios(LoadSettings settings, HttpClient client, int[] ids, StepRecorder recorder, Watchdog watchdog)
{
    public const string ById = "by_id_Customer";
    public const string Control = "control_health";

    private const string Body = "<Parameters />";

    private int _next = -1;

    public ScenarioProps ByIdScenario() =>
        Scenario.Create(ById, async ctx =>
            {
                recorder.Start();
                var id = ids[(int)((uint)Interlocked.Increment(ref _next) % ids.Length)];
                var (status, latency, bytes, startedAt) = await SendAsync(HttpMethod.Post, $"select/Customer/{id}", Body);

                var ok = status == HttpStatusCode.OK;
                recorder.Record(ById, startedAt, latency, ok);
                if (InBaselineWindow(startedAt))
                {
                    watchdog.SetBaseline(latency * 1.2);
                }

                if (watchdog.ObserveWork(recorder.Now, latency, ok) is { } reason)
                {
                    ctx.StopCurrentTest(reason);
                }

                return ok ? Response.Ok(statusCode: "200", sizeBytes: bytes) : Response.Fail(statusCode: ((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture));
            })
            .WithoutWarmUp()
            .WithLoadSimulations(Steps());

    public ScenarioProps ControlScenario() =>
        Scenario.Create(Control, async ctx =>
            {
                recorder.Start();
                var (status, latency, bytes, startedAt) = await SendAsync(HttpMethod.Get, "health", null);

                var ok = status == HttpStatusCode.OK;
                recorder.Record(Control, startedAt, latency, ok);
                if (InBaselineWindow(startedAt))
                {
                    watchdog.AddControlBaseline(latency);
                }
                else if (watchdog.ObserveControl(latency, ok) is { } reason)
                {
                    ctx.StopCurrentTest(reason);
                }

                return ok ? Response.Ok(statusCode: "200", sizeBytes: bytes) : Response.Fail(statusCode: ((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture));
            })
            .WithoutWarmUp()
            .WithLoadSimulations(Simulation.Inject(rate: 1, interval: TimeSpan.FromSeconds(2), during: settings.Total));

    /// <summary>After warm-up of the first step, when it is the single-request step.</summary>
    private bool InBaselineWindow(TimeSpan startedAt) =>
        settings.Steps[0] == 1 && startedAt >= settings.WarmUp && startedAt < settings.StepDuration;

    private LoadSimulation[] Steps() =>
        [.. settings.Steps.SelectMany(c => new[]
        {
            Simulation.KeepConstant(copies: c, during: settings.StepDuration),
            Simulation.Pause(settings.Pause),
        })];

    private async Task<(HttpStatusCode Status, TimeSpan Latency, long Bytes, TimeSpan StartedAt)> SendAsync(HttpMethod method, string path, string? body)
    {
        var startedAt = recorder.Now;
        var started = Stopwatch.GetTimestamp();
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/xml");
        }

        try
        {
            using var response = await client.SendAsync(request);
            var payload = await response.Content.ReadAsByteArrayAsync();
            return (response.StatusCode, Stopwatch.GetElapsedTime(started), payload.LongLength, startedAt);
        }
        catch (HttpRequestException)
        {
            return (HttpStatusCode.ServiceUnavailable, Stopwatch.GetElapsedTime(started), 0, startedAt);
        }
        catch (TaskCanceledException)
        {
            return (HttpStatusCode.GatewayTimeout, Stopwatch.GetElapsedTime(started), 0, startedAt);
        }
    }
}
