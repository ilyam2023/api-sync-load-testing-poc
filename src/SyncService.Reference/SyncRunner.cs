using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;

namespace SyncService.Reference;

/// <summary>
/// Minimal reference implementation of one sync run: read the change journal through the
/// session, collapse it to changed rows, read each row by ID without the cookie, write the replica.
/// It stands in for the real sync service; the tests talk to it
/// only through <see cref="RunAsync"/> and the fake's counters.
/// </summary>
public sealed class SyncRunner(SourceApiClient client, SyncOptions options, ReplicaStore replica, TimeProvider? time = null)
{
    private const string JournalTable = "ChangeLog";
    private const string Unauthorized = "The API rejected the credentials (401); run stopped without retries";

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<(string Table, int Id), string> _pending = [];
    private readonly ConcurrentDictionary<string, byte> _unreadable = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>ChangeID of the last journal entry applied.</summary>
    public long Cursor { get; private set; }

    public async Task<SyncRunResult> RunAsync(CancellationToken cancellationToken = default)
    {
        using var run = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        long journalEnd;
        try
        {
            journalEnd = await ReadJournalAsync(run.Token);
        }
        catch (SourceApiException e)
        {
            return Failed(e.Status == HttpStatusCode.Unauthorized ? Unauthorized : e.Message, TimeSpan.Zero);
        }

        foreach (var deleted in _pending.Where(p => p.Value == "Delete").Select(p => p.Key).ToList())
        {
            replica.Delete(deleted.Table, deleted.Id);
            _pending.Remove(deleted);
        }

        var outcomes = new ConcurrentDictionary<(string Table, int Id), ReadOutcome>();
        using var limiter = options.ByIdConcurrencyLimit is { } limit ? new SemaphoreSlim(limit, limit) : null;

        var started = Stopwatch.GetTimestamp();
        await Task.WhenAll(_pending.Keys.Select(async row => outcomes[row] = await ReadRowAsync(row, limiter, run)));
        var readDuration = Stopwatch.GetElapsedTime(started);

        if (outcomes.Values.Contains(ReadOutcome.Unauthorized))
        {
            return Failed(Unauthorized, readDuration);
        }

        foreach (var (row, outcome) in outcomes)
        {
            if (outcome is ReadOutcome.Read or ReadOutcome.Unreadable)
            {
                _pending.Remove(row);
            }
        }

        var read = outcomes.Count(o => o.Value == ReadOutcome.Read);
        var failed = outcomes.Count(o => o.Value == ReadOutcome.Failed);
        if (failed > 0)
        {
            return Failed($"{failed} rows failed after {options.MaxAttempts} attempts; cursor kept", readDuration, read, failed);
        }

        Cursor = journalEnd;
        return new SyncRunResult(RunStatus.Succeeded, read, 0, [.. _unreadable.Keys], readDuration);
    }

    private SyncRunResult Failed(string error, TimeSpan readDuration, int read = 0, int failed = 0) =>
        new(RunStatus.Failed, read, failed, [.. _unreadable.Keys], readDuration, error);

    private async Task<long> ReadJournalAsync(CancellationToken cancellationToken)
    {
        var end = Cursor;
        for (var page = 0; ; page++)
        {
            var entries = await client.SelectPageAsync(JournalTable, page, options.JournalPageSize, "ChangeID", cancellationToken);
            foreach (var entry in entries)
            {
                var id = long.Parse(entry["ChangeID"]!, CultureInfo.InvariantCulture);
                if (id <= Cursor)
                {
                    continue;
                }

                // Entries arrive in ChangeID order, so the last action per row wins.
                _pending[(entry["TableName"]!, int.Parse(entry["RowID"]!, CultureInfo.InvariantCulture))] = entry["Action"]!;
                end = Math.Max(end, id);
            }

            if (entries.Count < options.JournalPageSize)
            {
                return end;
            }
        }
    }

    private async Task<ReadOutcome> ReadRowAsync((string Table, int Id) row, SemaphoreSlim? limiter, CancellationTokenSource run)
    {
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                if (limiter is not null)
                {
                    await limiter.WaitAsync(run.Token);
                }

                Attempt result;
                try
                {
                    // Checked after the limiter: a row that queued before the first 403 must not send a request.
                    if (_unreadable.ContainsKey(row.Table))
                    {
                        return ReadOutcome.Unreadable;
                    }

                    result = await AttemptAsync(row, run.Token);
                }
                finally
                {
                    limiter?.Release();
                }

                switch (result.Kind)
                {
                    case AttemptKind.Ok:
                        if (result.Row is null)
                        {
                            replica.Delete(row.Table, row.Id);
                        }
                        else
                        {
                            replica.Upsert(row.Table, row.Id, result.Row);
                        }

                        return ReadOutcome.Read;
                    case AttemptKind.Forbidden:
                        // A table this account may not read. It is marked not readable; the run goes on.
                        _unreadable.TryAdd(row.Table, 0);
                        return ReadOutcome.Unreadable;
                    case AttemptKind.Unauthorized:
                        await run.CancelAsync();
                        return ReadOutcome.Unauthorized;
                    case AttemptKind.Permanent:
                        return ReadOutcome.Failed;
                    case AttemptKind.Transient when attempt >= options.MaxAttempts:
                        return ReadOutcome.Failed;
                }

                await Task.Delay(Backoff(attempt), _time, run.Token);
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            return ReadOutcome.Cancelled;
        }
    }

    private async Task<Attempt> AttemptAsync((string Table, int Id) row, CancellationToken runToken)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(runToken);
        attempt.CancelAfter(options.AttemptTimeout);
        try
        {
            var response = await client.SelectByIdAsync(row.Table, row.Id, attempt.Token);
            return response.Status switch
            {
                HttpStatusCode.OK => new Attempt(AttemptKind.Ok, response.Row),
                HttpStatusCode.Unauthorized => new Attempt(AttemptKind.Unauthorized),
                HttpStatusCode.Forbidden => new Attempt(AttemptKind.Forbidden),
                HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError => new Attempt(AttemptKind.Transient),
                _ => new Attempt(AttemptKind.Permanent),
            };
        }
        catch (OperationCanceledException) when (!runToken.IsCancellationRequested)
        {
            return new Attempt(AttemptKind.Transient);
        }
        catch (HttpRequestException)
        {
            return new Attempt(AttemptKind.Transient);
        }
    }

    /// <summary>Exponential backoff with up to 20 % jitter on top, so the floor stays deterministic.</summary>
    private TimeSpan Backoff(int attempt) =>
        options.BaseBackoff * Math.Pow(2, attempt - 1) * (1 + (Random.Shared.NextDouble() * 0.2));

    private enum AttemptKind
    {
        Ok,
        Transient,
        Permanent,
        Forbidden,
        Unauthorized,
    }

    private enum ReadOutcome
    {
        Read,
        Unreadable,
        Unauthorized,
        Failed,
        Cancelled,
    }

    private readonly record struct Attempt(AttemptKind Kind, IReadOnlyDictionary<string, string?>? Row = null);
}
