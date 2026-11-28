using System.Security.Cryptography;
using System.Text;
using SourceApi.Fake;

namespace SyncService.Tests.Infrastructure;

/// <summary>
/// Row-by-row comparison of the replica with the fake's reference data.
/// The hash input is unambiguous: column position, then a NULL marker or the UTF-8 length and bytes.
/// </summary>
internal static class Reconciliation
{
    public static IReadOnlyList<int> Diff(TableData reference, IReadOnlyDictionary<int, IReadOnlyDictionary<string, string?>> replica)
    {
        var differences = reference.Rows
            .Where(r => !replica.TryGetValue(r.Key, out var copy) || !RowHash(reference.Columns, r.Value).SequenceEqual(RowHash(reference.Columns, copy)))
            .Select(r => r.Key);

        var extra = replica.Keys.Where(id => !reference.Rows.ContainsKey(id));
        return [.. differences.Concat(extra).Order()];
    }

    private static byte[] RowHash(IReadOnlyList<string> columns, IReadOnlyDictionary<string, string?> row)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var i = 0; i < columns.Count; i++)
        {
            hash.AppendData(BitConverter.GetBytes(i));
            if (!row.TryGetValue(columns[i], out var value) || value is null)
            {
                hash.AppendData([0xFF]);
                continue;
            }

            var bytes = Encoding.UTF8.GetBytes(value);
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
        }

        return hash.GetHashAndReset();
    }
}
