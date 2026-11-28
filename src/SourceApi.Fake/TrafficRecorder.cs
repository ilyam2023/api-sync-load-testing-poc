using System.Collections.Concurrent;
using System.Diagnostics;

namespace SourceApi.Fake;

internal sealed class TrafficRecorder
{
    private readonly ConcurrentDictionary<RowKey, RowTraffic> _rows = new();
    private readonly ConcurrentDictionary<int, long> _statuses = new();
    private readonly ConcurrentDictionary<string, byte> _sessions = new(StringComparer.Ordinal);

    private long _sequence;
    private long _byId;
    private long _byIdWithCookie;
    private long _retriesWhileAlive;
    private long _byIdResidenceTicks;
    private long _byIdCompleted;
    private int _inFlight;
    private int _maxInFlight;
    private int _inFlightById;
    private int _maxInFlightById;

    public Scope Begin(RequestKind kind, string? table, int? id, string? cookie)
    {
        var sequence = Interlocked.Increment(ref _sequence);
        Raise(ref _inFlight, ref _maxInFlight);

        if (cookie is not null)
        {
            _sessions.TryAdd(cookie, 0);
        }

        var attempt = 1;
        var attemptIndex = -1;
        RowTraffic? row = null;
        if (kind == RequestKind.ById && table is not null && id is not null)
        {
            Interlocked.Increment(ref _byId);
            Raise(ref _inFlightById, ref _maxInFlightById);
            if (cookie is not null)
            {
                Interlocked.Increment(ref _byIdWithCookie);
            }

            row = _rows.GetOrAdd(new RowKey(table, id.Value), _ => new RowTraffic());
            bool alive;
            (attempt, alive) = row.Arrive(DateTimeOffset.UtcNow);
            attemptIndex = attempt - 1;
            if (alive)
            {
                Interlocked.Increment(ref _retriesWhileAlive);
            }
        }

        return new Scope(this, new FakeRequest(sequence, kind, table, id, attempt, cookie is not null), row, attemptIndex);
    }

    public FakeApiStats Snapshot()
    {
        var completed = Interlocked.Read(ref _byIdCompleted);
        return new FakeApiStats
        {
            TotalRequests = Interlocked.Read(ref _sequence),
            ByIdRequests = Interlocked.Read(ref _byId),
            MaxInFlight = Volatile.Read(ref _maxInFlight),
            MaxInFlightById = Volatile.Read(ref _maxInFlightById),
            ByIdRequestsWithCookie = Interlocked.Read(ref _byIdWithCookie),
            SessionsUsed = _sessions.Count,
            RetriesWhileOriginalAlive = Interlocked.Read(ref _retriesWhileAlive),
            MeanByIdResidence = completed == 0
                ? TimeSpan.Zero
                : TimeSpan.FromTicks(Interlocked.Read(ref _byIdResidenceTicks) / completed),
            ResponsesByStatus = new Dictionary<int, long>(_statuses),
            AttemptsByRow = _rows.ToDictionary(r => r.Key, r => r.Value.Arrivals),
        };
    }

    private static void Raise(ref int current, ref int max)
    {
        var now = Interlocked.Increment(ref current);
        int seen;
        while (now > (seen = Volatile.Read(ref max)) && Interlocked.CompareExchange(ref max, now, seen) != seen)
        {
        }
    }

    private void Complete(Scope scope, int statusCode)
    {
        _statuses.AddOrUpdate(statusCode, 1, (_, n) => n + 1);
        Interlocked.Decrement(ref _inFlight);

        if (scope.Row is not null)
        {
            scope.Row.Leave(scope.AttemptIndex, statusCode, DateTimeOffset.UtcNow);
            Interlocked.Decrement(ref _inFlightById);
            Interlocked.Add(ref _byIdResidenceTicks, scope.Elapsed.Ticks);
            Interlocked.Increment(ref _byIdCompleted);
        }
    }

    internal sealed class Scope(TrafficRecorder owner, FakeRequest request, RowTraffic? row, int attemptIndex)
    {
        private readonly long _started = Stopwatch.GetTimestamp();
        private int _completed;

        public FakeRequest Request { get; } = request;

        internal RowTraffic? Row { get; } = row;

        internal int AttemptIndex { get; } = attemptIndex;

        internal TimeSpan Elapsed => Stopwatch.GetElapsedTime(_started);

        public void Complete(int statusCode)
        {
            if (Interlocked.Exchange(ref _completed, 1) == 0)
            {
                owner.Complete(this, statusCode);
            }
        }
    }

    internal sealed class RowTraffic
    {
        private readonly List<RowAttempt> _attempts = [];
        private int _active;

        public IReadOnlyList<RowAttempt> Arrivals
        {
            get
            {
                lock (_attempts)
                {
                    return [.. _attempts];
                }
            }
        }

        public (int Attempt, bool OriginalAlive) Arrive(DateTimeOffset at)
        {
            lock (_attempts)
            {
                _attempts.Add(new RowAttempt(at, null, null));
                var alive = _active > 0;
                _active++;
                return (_attempts.Count, alive);
            }
        }

        public void Leave(int index, int statusCode, DateTimeOffset at)
        {
            lock (_attempts)
            {
                _active--;
                _attempts[index] = _attempts[index] with { Completed = at, StatusCode = statusCode };
            }
        }
    }
}
