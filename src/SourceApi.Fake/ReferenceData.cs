using System.Collections.Concurrent;
using System.Globalization;

namespace SourceApi.Fake;

/// <summary>A row as the API returns it: column name to raw text, <c>null</c> for NULL.</summary>
public sealed class Row : Dictionary<string, string?>
{
    public Row()
        : base(StringComparer.Ordinal)
    {
    }
}

public sealed record TableData(string Name, IReadOnlyList<string> Columns, IReadOnlyDictionary<int, Row> Rows)
{
    public string KeyColumn => Columns[0];
}

/// <summary>Source of truth of the fake. Reconciliation compares the replica with it row by row.</summary>
public sealed class ReferenceData
{
    private readonly ConcurrentDictionary<string, TableData> _tables = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<TableData> Tables => _tables.Values;

    public TableData this[string table] => _tables[table];

    public bool TryGet(string table, out TableData data) => _tables.TryGetValue(table, out data!);

    public void Put(TableData table) => _tables[table.Name] = table;

    /// <summary>
    /// Synthetic rows of the given width. The first column is <c>{Table}ID</c>;
    /// values are deterministic so a failed reconciliation is reproducible.
    /// </summary>
    public TableData Generate(string table, int columns, IEnumerable<int> ids)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);

        var names = new List<string>(columns) { table + "ID" };
        names.AddRange(Enumerable.Range(1, columns - 1).Select(i => $"Column{i:D2}"));

        var rows = ids.ToDictionary(id => id, id =>
        {
            var row = new Row { [names[0]] = id.ToString(CultureInfo.InvariantCulture) };
            for (var c = 1; c < names.Count; c++)
            {
                row[names[c]] = c % 7 == 0 ? null : $"{table}-{id}-{c}";
            }

            return row;
        });

        var data = new TableData(table, names, rows);
        Put(data);
        return data;
    }

    public void Clear() => _tables.Clear();
}
