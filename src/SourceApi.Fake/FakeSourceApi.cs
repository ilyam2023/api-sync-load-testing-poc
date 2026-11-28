using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace SourceApi.Fake;

/// <summary>
/// In-process fake of the source REST API on Kestrel. Serves the subset of the API the sync uses,
/// models server capacity, injects faults and counts what the client does.
/// </summary>
public sealed class FakeSourceApi : IAsyncDisposable
{
    public const string SessionCookie = "api_session";
    public const string BasePath = "/api/";

    private readonly WebApplication _app;
    private readonly FakeApiOptions _options;
    private CapacityModel _capacity;
    private TrafficRecorder _recorder = new();

    private FakeSourceApi(WebApplication app, FakeApiOptions options)
    {
        _app = app;
        _options = options;
        _capacity = new CapacityModel(options);
    }

    /// <summary>Base address of the API, for example http://127.0.0.1:5123/api/.</summary>
    public Uri BaseAddress { get; private set; } = null!;

    public FakeApiOptions Options => _options;

    public ReferenceData Data { get; } = new();

    public Journal Journal { get; } = new();

    public FaultPlan Faults { get; } = new();

    public FakeApiStats Stats => _recorder.Snapshot();

    /// <param name="url">Listen address; port 0 picks a free port.</param>
    public static async Task<FakeSourceApi> StartAsync(
        FakeApiOptions? options = null,
        string url = "http://127.0.0.1:0",
        CancellationToken cancellationToken = default)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls(url);
        builder.Logging.ClearProviders();

        var app = builder.Build();
        var fake = new FakeSourceApi(app, options ?? new FakeApiOptions());
        fake.MapEndpoints();

        await app.StartAsync(cancellationToken);
        fake.BaseAddress = new Uri(new Uri(app.Urls.First()), BasePath);
        return fake;
    }

    /// <summary>Drops data, journal, faults, counters and queued sessions.</summary>
    public void Reset()
    {
        Data.Clear();
        Journal.Clear();
        Faults.Clear();
        _recorder = new TrafficRecorder();
        _capacity = new CapacityModel(_options);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private void MapEndpoints()
    {
        var api = _app.MapGroup(BasePath.TrimEnd('/'));

        api.MapGet("health", http =>
            ServeAsync(http, RequestKind.Metadata, null, null, () => (200, ApiXml.Health())));

        api.MapPost("select/{table}/{id:int}", (HttpContext http, string table, int id) =>
            ServeAsync(http, RequestKind.ById, table, id, () => SelectById(table, id)));

        api.MapPost("select/{table}", async (HttpContext http, string table) =>
        {
            var body = await new StreamReader(http.Request.Body).ReadToEndAsync(http.RequestAborted);
            var page = ApiXml.ParseOptions(body, _options.MaxPageSize);
            await ServeAsync(http, RequestKind.Page, table, null, () => SelectPage(table, page));
        });

        _app.MapGet("/_fake/stats", () => Results.Json(Stats));
        _app.MapPost("/_fake/reset", () =>
        {
            Reset();
            return Results.NoContent();
        });
    }

    private async Task ServeAsync(HttpContext http, RequestKind kind, string? table, int? id, Func<(int Status, string Body)> respond)
    {
        var cookie = http.Request.Cookies[SessionCookie];
        var scope = _recorder.Begin(kind, table, id, cookie);
        var status = StatusCodes.Status500InternalServerError;
        try
        {
            // Set-Cookie on every response: a client that keeps cookies
            // will send it back and give itself away. A cookie-less request opens a session of its own.
            http.Response.Cookies.Append(SessionCookie, cookie ?? Guid.NewGuid().ToString("N"));

            if (!Authenticated(http.Request))
            {
                status = StatusCodes.Status401Unauthorized;
                await WriteAsync(http, status, ApiXml.Error("Invalid credentials"));
                return;
            }

            var serviceTime = _options.ServiceTime;
            switch (Faults.Match(scope.Request))
            {
                case Fault.Status fault:
                    status = fault.Code;
                    await WriteAsync(http, status, ApiXml.Error($"Injected {fault.Code}"));
                    return;
                case Fault.Timeout:
                    serviceTime = _options.ServerTimeout + TimeSpan.FromTicks(1);
                    break;
                case Fault.Delay fault:
                    serviceTime = fault.Duration;
                    break;
                case Fault.SlowDown fault:
                    serviceTime *= fault.Factor;
                    break;
            }

            if (!await _capacity.ExecuteAsync(cookie, serviceTime))
            {
                await WriteAsync(http, status, ApiXml.Error("The request timed out"));
                return;
            }

            (status, var body) = respond();
            await WriteAsync(http, status, body);
        }
        finally
        {
            scope.Complete(status);
        }
    }

    private (int, string) SelectById(string table, int id)
    {
        if (!Data.TryGet(table, out var data))
        {
            return (StatusCodes.Status404NotFound, ApiXml.Error($"Unknown table {table}"));
        }

        return (StatusCodes.Status200OK, ApiXml.Rows(table, data.Rows.TryGetValue(id, out var row) ? [row] : []));
    }

    private (int, string) SelectPage(string table, PageOptions page)
    {
        IEnumerable<Row> rows;
        if (string.Equals(table, Journal.TableName, StringComparison.OrdinalIgnoreCase))
        {
            rows = Journal.Entries.Select(Journal.ToRow);
        }
        else if (Data.TryGet(table, out var data))
        {
            rows = data.Rows.OrderBy(r => r.Key).Select(r => r.Value);
        }
        else
        {
            return (StatusCodes.Status404NotFound, ApiXml.Error($"Unknown table {table}"));
        }

        return (StatusCodes.Status200OK, ApiXml.Rows(table, rows.Skip(page.Index * page.Size).Take(page.Size)));
    }

    private bool Authenticated(HttpRequest request) =>
        request.Headers["X-Api-User"] == _options.Username &&
        request.Headers["X-Api-Key"] == _options.Password;

    private static async Task WriteAsync(HttpContext http, int status, string body)
    {
        if (http.RequestAborted.IsCancellationRequested)
        {
            return;
        }

        try
        {
            http.Response.StatusCode = status;
            http.Response.ContentType = ApiXml.ContentType;
            await http.Response.WriteAsync(body, http.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            // The client gave up; the server-side work is already accounted for.
        }
    }
}
