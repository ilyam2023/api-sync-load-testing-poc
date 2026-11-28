namespace SyncService.Reference;

public enum RunStatus
{
    Succeeded,
    Failed,
}

public sealed record SyncRunResult(
    RunStatus Status,
    int RowsRead,
    int RowsFailed,
    IReadOnlyCollection<string> UnreadableTables,
    TimeSpan ReadDuration,
    string? Error = null);
