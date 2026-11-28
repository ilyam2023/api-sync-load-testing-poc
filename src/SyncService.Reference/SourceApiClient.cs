using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;

namespace SyncService.Reference;

public sealed record SelectResult(HttpStatusCode Status, IReadOnlyDictionary<string, string?>? Row);

public sealed class SourceApiException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>
/// Source API client with two connection modes:
/// one cookie session for requests whose order matters (schema, journal) and
/// cookie-less requests for reads by ID, so that each gets a server session of its own.
/// </summary>
public sealed class SourceApiClient : IDisposable
{
    private const string XmlMediaType = "application/xml";

    private readonly HttpClient _session;
    private readonly HttpClient _byId;

    public SourceApiClient(SyncOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _session = Create(options, new SocketsHttpHandler { UseCookies = true, CookieContainer = new CookieContainer() });
        _byId = Create(options, new SocketsHttpHandler { UseCookies = false });
    }

    public async Task<IReadOnlyList<IReadOnlyDictionary<string, string?>>> SelectPageAsync(
        string table, int pageIndex, int pageSize, string orderBy, CancellationToken cancellationToken)
    {
        var body = Parameters(
            ("pageSize", pageSize.ToString(CultureInfo.InvariantCulture)),
            ("pageIndex", pageIndex.ToString(CultureInfo.InvariantCulture)),
            ("orderBy", orderBy));

        using var response = await _session.PostAsync(new Uri($"select/{table}", UriKind.Relative), body, cancellationToken);
        var xml = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new SourceApiException(response.StatusCode, $"select/{table} page {pageIndex} returned {(int)response.StatusCode}");
        }

        return ParseRows(xml);
    }

    public async Task<SelectResult> SelectByIdAsync(string table, int id, CancellationToken cancellationToken)
    {
        var body = Parameters();
        using var response = await _byId.PostAsync(
            new Uri(FormattableString.Invariant($"select/{table}/{id}"), UriKind.Relative), body, cancellationToken);

        if (response.StatusCode != HttpStatusCode.OK)
        {
            return new SelectResult(response.StatusCode, null);
        }

        var rows = ParseRows(await response.Content.ReadAsStringAsync(cancellationToken));
        return new SelectResult(response.StatusCode, rows.Count > 0 ? rows[0] : null);
    }

    public void Dispose()
    {
        _session.Dispose();
        _byId.Dispose();
    }

    private static HttpClient Create(SyncOptions options, SocketsHttpHandler handler)
    {
        handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
        var client = new HttpClient(handler) { BaseAddress = options.BaseAddress, Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.Add("X-Api-User", options.Username);
        client.DefaultRequestHeaders.Add("X-Api-Key", options.Password);
        client.DefaultRequestHeaders.Accept.ParseAdd(XmlMediaType);
        return client;
    }

    private static StringContent Parameters(params (string Name, string Value)[] values) =>
        new(new XElement("Parameters", values.Select(v => new XElement(v.Name, v.Value))).ToString(SaveOptions.DisableFormatting),
            Encoding.UTF8, XmlMediaType);

    private static List<IReadOnlyDictionary<string, string?>> ParseRows(string xml) =>
        XDocument.Parse(xml).Root!.Elements()
            .Select(row => (IReadOnlyDictionary<string, string?>)row.Elements().ToDictionary(
                c => c.Name.LocalName,
                c => (string?)c.Attribute("isNull") == "true" ? null : c.Value,
                StringComparer.Ordinal))
            .ToList();
}
