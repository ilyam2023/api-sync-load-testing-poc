using SyncService.Reference;
using SyncService.Tests.Infrastructure;

namespace SyncService.Tests.Resilience;

/// <summary>TC-17: 401 stops the run without retries; 403 on a table marks it not readable.</summary>
public sealed class AccessTests
{
    private static readonly string[] TenTables = [.. Enumerable.Range(1, 10).Select(i => $"Table{i:D2}")];

    [Fact]
    [Trait("Suite", "PR")]
    public async Task Forbidden_table_is_skipped_and_the_run_continues()
    {
        await using var harness = await SyncHarness.StartAsync();
        var tables = harness.SeedChangedRows(1_000, TenTables, columns: 20);
        string[] forbidden = ["Table02", "Table05", "Table09"];
        foreach (var table in forbidden)
        {
            harness.Api.Faults.ForbidTable(table);
        }

        var run = await harness.SyncNowAsync();

        Assert.Equal(RunStatus.Succeeded, run.Status);
        Assert.Equal(forbidden.Order(), run.UnreadableTables.Order());
        Baseline.MatchesReference(harness, tables.Where(t => !forbidden.Contains(t.Name)));

        var stats = harness.Api.Stats;
        foreach (var table in forbidden)
        {
            Assert.Empty(harness.Replica.Rows(table));

            // Only requests already in flight when the first 403 arrived; never a retry.
            var requests = stats.AttemptsByRow.Where(r => r.Key.Table == table).Sum(r => r.Value.Count);
            Assert.InRange(requests, 1, harness.Options.ByIdConcurrencyLimit!.Value);
        }
    }

    [Fact]
    [Trait("Suite", "PR")]
    public async Task Revoked_token_mid_run_stops_without_retries()
    {
        const int acceptedRequests = 300;
        await using var harness = await SyncHarness.StartAsync();
        harness.SeedChangedRows(1_000, TenTables, columns: 20);
        harness.Api.Faults.RejectCredentialsAfter(acceptedRequests);

        var run = await harness.SyncNowAsync();

        var stats = harness.Api.Stats;
        Assert.Equal(RunStatus.Failed, run.Status);
        Assert.Contains("401", run.Error, StringComparison.Ordinal);
        Assert.Equal(0, harness.Service.Cursor);
        Assert.InRange(stats.TotalRequests, acceptedRequests + 1, acceptedRequests + harness.Options.ByIdConcurrencyLimit!.Value);
        Assert.All(stats.AttemptsByRow.Values, a => Assert.Single(a));
    }

    [Fact]
    [Trait("Suite", "PR")]
    public async Task Rejected_credentials_stop_the_run_on_the_first_request()
    {
        await using var harness = await SyncHarness.StartAsync();
        harness.SeedChangedRows(1_000, TenTables, columns: 20);
        harness.Api.Faults.RejectCredentialsAfter(0);

        var run = await harness.SyncNowAsync();

        Assert.Equal(RunStatus.Failed, run.Status);
        Assert.Equal(1, harness.Api.Stats.TotalRequests);
    }
}
