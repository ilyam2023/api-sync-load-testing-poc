namespace SyncService.Reference;

/// <summary>
/// Settings of the reference sync. Defaults are on the CI time scale of the fake
/// (time scale 1/100: 60 s of server time is 600 ms).
/// </summary>
public sealed record SyncOptions
{
    public required Uri BaseAddress { get; init; }

    public string Username { get; init; } = "poc";

    public string Password { get; init; } = "poc";

    /// <summary>
    /// Concurrent by-ID reads. <c>null</c> reproduces a naive design:
    /// every changed row is requested at once, with no limit.
    /// </summary>
    public int? ByIdConcurrencyLimit { get; init; } = 8;

    /// <summary>First attempt plus retries, per row (retry budget).</summary>
    public int MaxAttempts { get; init; } = 4;

    /// <summary>Delay before the first retry; doubles on every next one, plus up to 20 % jitter.</summary>
    public TimeSpan BaseBackoff { get; init; } = TimeSpan.FromMilliseconds(20);

    /// <summary>
    /// Client timeout of one attempt. Aligned with the server timeout plus margin:
    /// a shorter value abandons requests the server is still running and retries them.
    /// </summary>
    public TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromMilliseconds(700);

    public int JournalPageSize { get; init; } = 1_000;
}
