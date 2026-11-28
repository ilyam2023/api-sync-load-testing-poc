using System.Globalization;

namespace SourceApi.Fake;

public enum JournalAction
{
    Insert,
    Update,
    Delete,
}

public sealed record JournalEntry(long ChangeId, string TableName, int RowId, JournalAction Action, DateTime ChangedAt);

/// <summary>The change journal of the source, served through the paged /select like any table.</summary>
public sealed class Journal
{
    public const string TableName = "ChangeLog";

    private readonly object _gate = new();
    private readonly List<JournalEntry> _entries = [];
    private readonly DateTime _start = new(2026, 9, 21, 8, 0, 0, DateTimeKind.Unspecified);

    public IReadOnlyList<JournalEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public Journal Inserted(string table, IEnumerable<int> ids) => Append(table, ids, JournalAction.Insert);

    public Journal Updated(string table, IEnumerable<int> ids) => Append(table, ids, JournalAction.Update);

    public Journal Deleted(string table, IEnumerable<int> ids) => Append(table, ids, JournalAction.Delete);

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }
    }

    internal static Row ToRow(JournalEntry e) => new()
    {
        ["ChangeID"] = e.ChangeId.ToString(CultureInfo.InvariantCulture),
        ["TableName"] = e.TableName,
        ["RowID"] = e.RowId.ToString(CultureInfo.InvariantCulture),
        ["Action"] = e.Action.ToString(),
        ["ChangedAt"] = e.ChangedAt.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture),
    };

    private Journal Append(string table, IEnumerable<int> ids, JournalAction action)
    {
        lock (_gate)
        {
            foreach (var id in ids)
            {
                var next = _entries.Count + 1;
                _entries.Add(new JournalEntry(next, table, id, action, _start.AddMilliseconds(next * 10)));
            }
        }

        return this;
    }
}
