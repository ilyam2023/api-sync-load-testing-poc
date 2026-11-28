using SourceApi.Fake;
using SyncService.Reference;
using SyncService.Tests.Infrastructure;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace SyncService.Tests.Load;

/// <summary>TC-02: a burst of 10,000 changed rows, and the seeded-defect run that must turn red.</summary>
public sealed class BurstTests(ITestOutputHelper output)
{
    // 20 ms per request keeps client-side overhead small next to server time, so Little's law holds within 30 %.
    private static readonly FakeApiOptions Server = new() { Capacity = 64, ServiceTime = TimeSpan.FromMilliseconds(20) };

    [Theory]
    [Trait("Suite", "PR")]
    [InlineData(8, 1)]
    [InlineData(32, 1)]
    [InlineData(32, 20)]
    public async Task Burst_of_10000_changes_never_exceeds_limit(int limit, int tableCount)
    {
        await using var harness = await SyncHarness.StartAsync(Server, o => o with { ByIdConcurrencyLimit = limit });
        var tables = harness.SeedChangedRows(10_000, Tables(tableCount));

        var run = await harness.SyncNowAsync();

        var stats = harness.Api.Stats;
        output.WriteLine($"limit {limit}: peak {stats.MaxInFlightById}, R {stats.MeanByIdResidence.TotalMilliseconds:F1} ms, read {run.ReadDuration.TotalSeconds:F2} s");

        Assert.Equal(RunStatus.Succeeded, run.Status);
        Baseline.All(harness, tables);
        Assert.Equal(10_000, stats.AttemptsByRow.Count);
        Assert.All(stats.AttemptsByRow.Values, attempts => Assert.Single(attempts));

        // The service uses its limit rather than staying far below it.
        Assert.Equal(limit, stats.MaxInFlightById);

        // Little's law: reading N rows at L concurrent requests of R each takes N * R / L.
        // Much faster means the limit is bypassed somewhere; much slower means it is not used.
        var expected = 10_000 * stats.MeanByIdResidence / limit;
        Assert.InRange(run.ReadDuration, expected * 0.7, expected * 1.3);
    }

    [Fact]
    [Trait("Suite", "PR")]
    public async Task Limit_check_turns_red_when_the_limit_is_removed()
    {
        const int limit = 8;
        await using var harness = await SyncHarness.StartAsync(Server, o => o with { ByIdConcurrencyLimit = null });
        harness.SeedChangedRows(2_000, ["Customer"]);

        var run = await harness.SyncNowAsync();

        var stats = harness.Api.Stats;
        output.WriteLine($"no limit: peak {stats.MaxInFlightById} concurrent by-ID requests, {stats.Responses(500)} server timeouts, run {run.Status}");

        // The same assertion that keeps TC-02 green must fail against the naive design.
        Assert.Throws<TrueException>(() => Baseline.ByIdWithinLimit(stats, limit));
    }

    private static string[] Tables(int count) =>
        count == 1 ? ["Customer"] : [.. Enumerable.Range(1, count).Select(i => $"Table{i:D2}")];
}
