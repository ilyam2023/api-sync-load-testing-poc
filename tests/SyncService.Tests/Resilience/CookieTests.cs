using SyncService.Reference;
using SyncService.Tests.Infrastructure;

namespace SyncService.Tests.Resilience;

/// <summary>TC-09: by-ID reads go without the cookie; journal pages share one session.</summary>
public sealed class CookieTests
{
    [Fact]
    [Trait("Suite", "PR")]
    public async Task By_id_reads_never_send_the_session_cookie()
    {
        await using var harness = await SyncHarness.StartAsync(configure: o => o with { JournalPageSize = 100 });
        var tables = harness.SeedChangedRows(500, ["Customer", "Order", "Invoice", "Product", "Shipment"], columns: 20);

        var run = await harness.SyncNowAsync();

        var stats = harness.Api.Stats;
        Assert.Equal(RunStatus.Succeeded, run.Status);
        Assert.Equal(0, stats.ByIdRequestsWithCookie);
        Assert.Equal(1, stats.SessionsUsed);
        Baseline.All(harness, tables);
    }
}
