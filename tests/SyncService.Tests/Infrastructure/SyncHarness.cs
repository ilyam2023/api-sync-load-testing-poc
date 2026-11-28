using SourceApi.Fake;
using SyncService.Reference;

namespace SyncService.Tests.Infrastructure;

/// <summary>
/// One fake API and one system under test, wired by base URL only.
/// To test a real service, replace <see cref="SyncNowAsync"/> with Sync now through
/// the Management API and status polling; the fake and every assertion stay as they are.
/// </summary>
internal sealed class SyncHarness : IAsyncDisposable
{
    private readonly SourceApiClient _client;

    private SyncHarness(FakeSourceApi api, SyncOptions options)
    {
        Api = api;
        Options = options;
        _client = new SourceApiClient(options);
        Service = new SyncRunner(_client, options, Replica);
    }

    public FakeSourceApi Api { get; }

    public SyncOptions Options { get; }

    public ReplicaStore Replica { get; } = new();

    public SyncRunner Service { get; }

    public static async Task<SyncHarness> StartAsync(
        FakeApiOptions? api = null,
        Func<SyncOptions, SyncOptions>? configure = null)
    {
        var fake = await FakeSourceApi.StartAsync(api);
        var options = new SyncOptions { BaseAddress = fake.BaseAddress };
        return new SyncHarness(fake, configure?.Invoke(options) ?? options);
    }

    public Task<SyncRunResult> SyncNowAsync() => Service.RunAsync();

    /// <summary>Generates <paramref name="rows"/> rows spread over the tables and journals them as updates.</summary>
    public IReadOnlyList<TableData> SeedChangedRows(int rows, IReadOnlyList<string> tables, int columns = 60)
    {
        var perTable = rows / tables.Count;
        var seeded = tables
            .Select((table, i) => Api.Data.Generate(table, columns, Enumerable.Range(1, perTable + (i < rows % tables.Count ? 1 : 0))))
            .ToList();

        foreach (var table in seeded)
        {
            Api.Journal.Updated(table.Name, table.Rows.Keys);
        }

        return seeded;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await Api.DisposeAsync();
    }
}
