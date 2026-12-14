using System.IO;
using System.Text.Json;
using AIQuotaBar.App.Tray;

namespace AIQuotaBar.App.Pro;

internal sealed record ActivityEntry(DateTimeOffset TimestampUtc, QuotaNotificationType Kind, string Message)
{
    internal static ActivityEntry Create(DateTimeOffset time, QuotaNotificationType kind, bool muted)
    {
        var description = kind switch
        {
            QuotaNotificationType.QuotaExhausted => "Quota exhausted",
            QuotaNotificationType.LowQuota => "Low quota warning",
            QuotaNotificationType.VerifiedRecovery => "Quota recovered",
            QuotaNotificationType.Surplus => "Unused quota before reset",
            QuotaNotificationType.PredictiveDepletion => "Fast burn warning",
            QuotaNotificationType.BankedResetExpiring => "Banked reset expiring",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return new(time.ToUniversalTime(), kind, muted ? description + " (muted)" : description);
    }

    internal bool IsSafe => Enum.IsDefined(Kind) && TimestampUtc.Offset == TimeSpan.Zero &&
        (Message == Create(TimestampUtc, Kind, false).Message || Message == Create(TimestampUtc, Kind, true).Message);
}

internal sealed class ActivityLogStorage
{
    private readonly string _file;
    private readonly List<ActivityEntry> _entries = [];
    internal IReadOnlyList<ActivityEntry> Entries => _entries;
    internal string? Status { get; private set; }

    internal ActivityLogStorage(string file)
    {
        _file = file;
        try
        {
            var path = LocalHistoryPath.EnsureLocalFile(file);
            if (!File.Exists(path)) return;
            using var input = File.OpenRead(path);
            if (input.Length > 65536) throw new JsonException();
            var saved = JsonSerializer.Deserialize<List<ActivityEntry?>>(input) ?? throw new JsonException();
            _entries.AddRange(saved.OfType<ActivityEntry>().Where(e => e.IsSafe).Take(100));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Status = "Saved activity could not be read."; }
    }

    internal void Add(QuotaNotificationType kind, bool muted, DateTimeOffset time)
    {
        _entries.Insert(0, ActivityEntry.Create(time, kind, muted));
        if (_entries.Count > 100) _entries.RemoveAt(100);
        try
        {
            var path = LocalHistoryPath.EnsureLocalFile(_file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = LocalHistoryPath.EnsureLocalFile(path + "." + Guid.NewGuid().ToString("N") + ".tmp");
            var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (output) JsonSerializer.Serialize(output, _entries);
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }
            Status = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Status = "Activity is available in memory. Saving failed."; }
    }

    internal void Clear()
    {
        _entries.Clear();
        try { File.Delete(LocalHistoryPath.EnsureLocalFile(_file)); Status = null; }
        catch (DirectoryNotFoundException) { Status = null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Status = "Saved activity could not be cleared."; }
    }
}
