using SourceApi.Fake;
using SyncService.Reference;
using SyncService.Tests.Infrastructure;

namespace SyncService.Tests.Resilience;

/// <summary>TC-06, retry part: transient errors are retried with backoff and within the budget.</summary>
public sealed class RetryTests
{
    [Fact]
    [Trait("Suite", "PR")]
    public async Task Transient_5xx_is_retried_with_growing_backoff()
    {
        await using var harness = await SyncHarness.StartAsync();
        var tables = harness.SeedChangedRows(200, ["Order"], columns: 70);
        harness.Api.Faults.FailFirstAttempts(2, statusCode: 503);

        var run = await harness.SyncNowAsync();

        Assert.Equal(RunStatus.Succeeded, run.Status);
        Baseline.All(harness, tables);

        // Measured at the server from the end of one attempt to the arrival of the next.
        // The tolerance covers timer and scheduling noise; it is far below the 20 ms that
        // a missing backoff or a missing doubling would show.
        var floor = harness.Options.BaseBackoff;
        var tolerance = TimeSpan.FromMilliseconds(5);
        Assert.All(harness.Api.Stats.AttemptsByRow.Values, attempts =>
        {
            Assert.Equal(3, attempts.Count);
            Assert.True(Pause(attempts, 1) >= floor - tolerance, $"first retry after {Pause(attempts, 1).TotalMilliseconds} ms");
            Assert.True(Pause(attempts, 2) >= (floor * 2) - tolerance, $"second retry after {Pause(attempts, 2).TotalMilliseconds} ms");
        });
    }

    [Fact]
    [Trait("Suite", "PR")]
    public async Task Retries_stop_at_the_budget_and_the_cursor_stays()
    {
        await using var harness = await SyncHarness.StartAsync();
        harness.SeedChangedRows(50, ["Customer"]);
        harness.Api.Faults.FailFirstAttempts(int.MaxValue, statusCode: 500);

        var run = await harness.SyncNowAsync();

        Assert.Equal(RunStatus.Failed, run.Status);
        Assert.Equal(50, run.RowsFailed);
        Assert.Equal(0, harness.Service.Cursor);
        Assert.All(harness.Api.Stats.AttemptsByRow.Values, a => Assert.Equal(harness.Options.MaxAttempts, a.Count));
    }

    private static TimeSpan Pause(IReadOnlyList<RowAttempt> attempts, int retry) =>
        attempts[retry].Arrived - attempts[retry - 1].Completed!.Value;
}
