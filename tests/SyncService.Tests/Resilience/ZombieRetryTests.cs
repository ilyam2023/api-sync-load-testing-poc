using SourceApi.Fake;
using SyncService.Reference;
using SyncService.Tests.Infrastructure;
using Xunit.Abstractions;

namespace SyncService.Tests.Resilience;

/// <summary>
/// TC-08: a response slower than the client's attempt timeout. The fake keeps a slot for a request
/// the client has abandoned, so a short attempt timeout shows up as "zombie" retries and as
/// server-side concurrency above the client's own limit.
/// </summary>
public sealed class ZombieRetryTests(ITestOutputHelper output)
{
    private const int Limit = 8;
    private static readonly FakeApiOptions Server = new() { Capacity = 64 };

    [Fact]
    [Trait("Suite", "PR")]
    public async Task Attempt_timeout_aligned_with_server_sends_no_zombie_retries()
    {
        await using var harness = await SyncHarness.StartAsync(Server, o => o with { ByIdConcurrencyLimit = Limit });
        var tables = Arrange(harness);

        var run = await harness.SyncNowAsync();

        var stats = harness.Api.Stats;
        Assert.Equal(RunStatus.Succeeded, run.Status);
        Assert.Equal(0, stats.RetriesWhileOriginalAlive);
        Baseline.All(harness, tables);
    }

    [Fact]
    [Trait("Suite", "PR")]
    public async Task Short_attempt_timeout_is_caught_as_zombie_retries()
    {
        // Seeded defect: a 10 s attempt timeout against a 60 s server, on the CI time scale.
        await using var harness = await SyncHarness.StartAsync(Server, o => o with
        {
            ByIdConcurrencyLimit = Limit,
            AttemptTimeout = TimeSpan.FromMilliseconds(100),
        });
        Arrange(harness);

        await harness.SyncNowAsync();

        var stats = harness.Api.Stats;
        output.WriteLine($"zombie retries {stats.RetriesWhileOriginalAlive}, server peak {stats.MaxInFlightById} with client limit {Limit}");
        Assert.True(stats.RetriesWhileOriginalAlive > 0);
        Assert.True(stats.MaxInFlightById > Limit, "abandoned requests should push server concurrency above the client limit");
    }

    /// <summary>200 rows; 20 % answer just under the server timeout, 5 % time out on the first attempt.</summary>
    private static IReadOnlyList<TableData> Arrange(SyncHarness harness)
    {
        var tables = harness.SeedChangedRows(200, ["Invoice"], columns: 90);
        var nearTimeout = harness.Api.Options.ServerTimeout * 0.98;
        harness.Api.Faults
            .When(r => r.Id % 5 == 0, new Fault.Delay(nearTimeout))
            .When(r => r.Id % 20 == 1 && r.Attempt == 1, new Fault.Timeout());
        return tables;
    }
}
