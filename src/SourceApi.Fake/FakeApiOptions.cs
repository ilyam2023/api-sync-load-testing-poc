namespace SourceApi.Fake;

/// <summary>
/// Capacity model and protocol settings of the fake. Defaults use the CI time scale
/// (time scale 1/100): 60 s of server time is 600 ms here, a by-ID read is 10 ms.
/// </summary>
public sealed record FakeApiOptions
{
    /// <summary>Requests the server processes at once. Requests above it wait in a queue.</summary>
    public int Capacity { get; init; } = 16;

    /// <summary>Server time of one request when it does not have to wait.</summary>
    public TimeSpan ServiceTime { get; init; } = TimeSpan.FromMilliseconds(10);

    /// <summary>Server-side request timeout.</summary>
    public TimeSpan ServerTimeout { get; init; } = TimeSpan.FromMilliseconds(600);

    /// <summary>Largest page /select returns.</summary>
    public int MaxPageSize { get; init; } = 1_000;

    public string Username { get; init; } = "poc";

    public string Password { get; init; } = "poc";

    /// <summary>Real-world timings: 500 ms per request and a 60 s server timeout.</summary>
    public static FakeApiOptions RealisticTimings(int capacity) => new()
    {
        Capacity = capacity,
        ServiceTime = TimeSpan.FromMilliseconds(500),
        ServerTimeout = TimeSpan.FromSeconds(60),
    };
}
