namespace SourceApi.Fake;

public readonly record struct RowKey(string Table, int Id);

/// <summary>One by-ID request as the server saw it; <see cref="Completed"/> is null while it runs.</summary>
public sealed record RowAttempt(DateTimeOffset Arrived, DateTimeOffset? Completed, int? StatusCode);

/// <summary>What the server saw. Tests assert on these counters, never on wall-clock time alone.</summary>
public sealed record FakeApiStats
{
    public required long TotalRequests { get; init; }

    public required long ByIdRequests { get; init; }

    /// <summary>Peak of requests being processed or queued at the server, of any kind.</summary>
    public required int MaxInFlight { get; init; }

    /// <summary>Peak of by-ID requests at the server, including ones the client has already abandoned.</summary>
    public required int MaxInFlightById { get; init; }

    public required long ByIdRequestsWithCookie { get; init; }

    /// <summary>Distinct session cookies the client sent back.</summary>
    public required int SessionsUsed { get; init; }

    /// <summary>A request for a row arrived while an earlier request for the same row was still running.</summary>
    public required long RetriesWhileOriginalAlive { get; init; }

    /// <summary>Mean time a by-ID request spent at the server: queueing plus service.</summary>
    public required TimeSpan MeanByIdResidence { get; init; }

    public required IReadOnlyDictionary<int, long> ResponsesByStatus { get; init; }

    /// <summary>Every by-ID request, per row, in arrival order.</summary>
    public required IReadOnlyDictionary<RowKey, IReadOnlyList<RowAttempt>> AttemptsByRow { get; init; }

    public long Responses(int statusCode) => ResponsesByStatus.GetValueOrDefault(statusCode);
}
