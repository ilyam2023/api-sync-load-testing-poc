namespace SourceApi.Fake;

public enum RequestKind
{
    ById,
    Page,
    Metadata,
}

/// <summary>What the fault rules see about an incoming request.</summary>
/// <param name="Sequence">1-based number of the request since the last reset.</param>
/// <param name="Attempt">1 for the first request for this row, 2 for the first retry, and so on.</param>
public sealed record FakeRequest(long Sequence, RequestKind Kind, string? Table, int? Id, int Attempt, bool HasCookie);

public abstract record Fault
{
    private Fault()
    {
    }

    /// <summary>Answer at once with this status code.</summary>
    public sealed record Status(int Code) : Fault;

    /// <summary>Hold the request until the server timeout, then fail it.</summary>
    public sealed record Timeout : Fault;

    /// <summary>Process the request, but with this fixed server time.</summary>
    public sealed record Delay(TimeSpan Duration) : Fault;

    /// <summary>Multiply the service time.</summary>
    public sealed record SlowDown(double Factor) : Fault;
}

/// <summary>Ordered fault rules; the first matching rule wins.</summary>
public sealed class FaultPlan
{
    private readonly object _gate = new();
    private readonly List<(Func<FakeRequest, bool> Match, Fault Fault)> _rules = [];

    public FaultPlan When(Func<FakeRequest, bool> match, Fault fault)
    {
        lock (_gate)
        {
            _rules.Add((match, fault));
        }

        return this;
    }

    /// <summary>A licensed module: every read of the table answers 403.</summary>
    public FaultPlan ForbidTable(string table) =>
        When(r => string.Equals(r.Table, table, StringComparison.OrdinalIgnoreCase), new Fault.Status(403));

    /// <summary>The token is revoked after this many requests.</summary>
    public FaultPlan RejectCredentialsAfter(long requests) =>
        When(r => r.Sequence > requests, new Fault.Status(401));

    /// <summary>The first <paramref name="attempts"/> by-ID requests for every row fail.</summary>
    public FaultPlan FailFirstAttempts(int attempts, int statusCode = 503) =>
        When(r => r.Kind == RequestKind.ById && r.Attempt <= attempts, new Fault.Status(statusCode));

    public FaultPlan SlowDownAfter(long requests, double factor) =>
        When(r => r.Sequence > requests, new Fault.SlowDown(factor));

    public void Clear()
    {
        lock (_gate)
        {
            _rules.Clear();
        }
    }

    internal Fault? Match(FakeRequest request)
    {
        lock (_gate)
        {
            foreach (var (match, fault) in _rules)
            {
                if (match(request))
                {
                    return fault;
                }
            }
        }

        return null;
    }
}
