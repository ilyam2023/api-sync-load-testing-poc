using System.Collections.Concurrent;

namespace SyncService.Reference;

/// <summary>In-memory stand-in for the replica database; a real service writes SQL Server.</summary>
public sealed class ReplicaStore
{
    private readonly ConcurrentDictionary<(string Table, int Id), IReadOnlyDictionary<string, string?>> _rows = new();

    public void Upsert(string table, int id, IReadOnlyDictionary<string, string?> row) => _rows[(table, id)] = row;

    public void Delete(string table, int id) => _rows.TryRemove((table, id), out _);

    public IReadOnlyDictionary<int, IReadOnlyDictionary<string, string?>> Rows(string table) =>
        _rows.Where(r => string.Equals(r.Key.Table, table, StringComparison.OrdinalIgnoreCase))
             .ToDictionary(r => r.Key.Id, r => r.Value);
}
