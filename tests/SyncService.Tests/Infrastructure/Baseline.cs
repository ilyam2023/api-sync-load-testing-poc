using SourceApi.Fake;
using SyncService.Reference;

namespace SyncService.Tests.Infrastructure;

/// <summary>Checks every CI scenario ends with.</summary>
internal static class Baseline
{
    /// <summary>Check 1: concurrent by-ID requests at the server never exceed the limit. No exceptions.</summary>
    public static void ByIdWithinLimit(FakeApiStats stats, int limit) =>
        Assert.True(
            stats.MaxInFlightById <= limit,
            $"The API saw {stats.MaxInFlightById} concurrent by-ID requests; the limit is {limit}.");

    /// <summary>Check 2: by-ID requests go without the cookie.</summary>
    public static void ByIdWithoutCookie(FakeApiStats stats) =>
        Assert.Equal(0, stats.ByIdRequestsWithCookie);

    /// <summary>Check 3: no row is requested more often than the retry budget allows.</summary>
    public static void WithinRetryBudget(FakeApiStats stats, SyncOptions options) =>
        Assert.All(stats.AttemptsByRow, row => Assert.InRange(row.Value.Count, 1, options.MaxAttempts));

    /// <summary>Check 4: the replica matches the reference, 0 differences.</summary>
    public static void MatchesReference(SyncHarness harness, IEnumerable<TableData> tables)
    {
        foreach (var table in tables)
        {
            Assert.Empty(Reconciliation.Diff(table, harness.Replica.Rows(table.Name)));
        }
    }

    public static void All(SyncHarness harness, IEnumerable<TableData> tables)
    {
        var stats = harness.Api.Stats;
        ByIdWithinLimit(stats, harness.Options.ByIdConcurrencyLimit ?? int.MaxValue);
        ByIdWithoutCookie(stats);
        WithinRetryBudget(stats, harness.Options);
        MatchesReference(harness, tables);
    }
}
