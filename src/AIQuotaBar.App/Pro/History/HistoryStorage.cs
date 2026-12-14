using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIQuotaBar.App.Pro;

internal enum HistoryLoadResult { Loaded, Unavailable, InvalidContent }
internal enum HistorySaveResult { Saved, Unavailable, Changed }

internal sealed class HistoryStorage(string path)
{
    private const int LegacyFormatVersion = 1;
    private const int FormatVersion = 3;
    private const int MaximumBytes = 8 * 1024 * 1024;
    private const int MaximumAbandonedWrites = 16;
    private const string PendingSuffix = ".pending";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true
    };

    private string? _revision;

    internal HistoryLoadResult Load(out IReadOnlyList<HistorySample> samples)
    {
        IReadOnlyList<HistorySample> loaded = [];
        var result = RunWithFileLock(file =>
        {
            using var input = OpenExisting(file);
            if (input is not null)
            {
                try
                {
                    var revision = GetRevision(input);
                    input.Position = 0;
                    loaded = ReadSavedSamples(input);
                    _revision = revision;
                }
                catch (Exception ex) when (ex is JsonException or InvalidDataException)
                {
                    return HistoryLoadResult.InvalidContent;
                }
            }

            // Only a valid or absent store is open for normal use.
            TryCleanAbandonedWrites(file);
            return HistoryLoadResult.Loaded;
        }, HistoryLoadResult.Unavailable);
        samples = loaded;
        return result;
    }

    internal HistorySaveResult Save(IReadOnlyList<HistorySample> samples) => RunWithFileLock(file =>
    {
        using (var existing = OpenExisting(file))
        {
            if (existing is { Length: > MaximumBytes })
                return HistorySaveResult.Changed;

            var revision = existing is null ? null : GetRevision(existing);
            if (!string.Equals(revision, _revision, StringComparison.Ordinal))
                return HistorySaveResult.Changed;
        }

        if (samples.Count == 0)
        {
            Delete(file);
            return HistorySaveResult.Saved;
        }

        var directory = Path.GetDirectoryName(file)!;
        var pending = Path.Combine(directory, $"{PendingPrefix(file)}{Guid.NewGuid():N}{PendingSuffix}");
        Directory.CreateDirectory(directory);
        LocalHistoryPath.EnsureLocalFile(pending);
        bool pendingCreated = false;
        try
        {
            string revision;
            using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                pendingCreated = true;
                JsonSerializer.Serialize(output, new HistoryFile(FormatVersion, samples), JsonOptions);
                output.Flush(flushToDisk: true);
                output.Position = 0;
                revision = GetRevision(output);
            }

            File.Move(pending, file, overwrite: true);
            pendingCreated = false;
            _revision = revision;
            return HistorySaveResult.Saved;
        }
        finally
        {
            if (pendingCreated)
                TryDeleteFile(pending);
        }
    }, HistorySaveResult.Unavailable);

    internal bool TryClear() => RunWithFileLock(file =>
    {
        bool cleaned = TryCleanAbandonedWrites(file);
        Delete(file);
        return cleaned;
    }, false);

    private void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (DirectoryNotFoundException)
        {
            // An absent parent cannot contain a saved history file.
        }

        _revision = null;
    }

    private TResult RunWithFileLock<TResult>(Func<string, TResult> operation, TResult unavailable)
    {
        try
        {
            var file = Path.GetFullPath(path);
            LocalHistoryPath.EnsureLocalFile(file);
            var lockId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.ToUpperInvariant())));
            using var mutex = new Mutex(false, @"Local\AIQuotaBar.App.Pro.History." + lockId);
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromMilliseconds(250)))
                    return unavailable;
            }
            catch (AbandonedMutexException)
            {
                // The operating system granted ownership after the previous writer exited.
            }

            try
            {
                for (int attempt = 0; ; attempt++)
                {
                    try { return operation(file); }
                    catch (IOException ex) when (attempt < 2 && (ex.HResult & 0xffff) is 32 or 33)
                    {
                        Thread.Sleep(15 * (attempt + 1));
                    }
                }
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            return unavailable;
        }
    }

    private static FileStream? OpenExisting(string file)
    {
        try
        {
            return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static string GetRevision(Stream stream)
    {
        if (stream.Length > MaximumBytes)
            throw new InvalidDataException();

        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static IReadOnlyList<HistorySample> ReadSavedSamples(Stream input, bool legacyOnly = false)
    {
        if (input.Length > MaximumBytes)
            throw new InvalidDataException();

        var data = JsonSerializer.Deserialize<HistoryFile>(input, JsonOptions);
        if (data is not { Version: LegacyFormatVersion or 2 or FormatVersion } || data.Samples is null ||
            (legacyOnly && data.Version != LegacyFormatVersion) || data.Samples.Count > QuotaHistory.MaximumSamples ||
            data.Samples.Any(point => !point.IsValid || (data.Version == LegacyFormatVersion && point.OtherDurationMinutes is not null)))
        {
            throw new InvalidDataException();
        }

        return data.Samples;
    }

    private static string PendingPrefix(string file) => Path.GetFileName(file) + ".aiquotabar-";

    private static bool TryCleanAbandonedWrites(string file)
    {
        try
        {
            var directory = Path.GetDirectoryName(file)!;
            if (!Directory.Exists(directory))
                return true;

            var prefix = PendingPrefix(file);
            var ownedWrites = Directory.EnumerateFiles(directory, $"{prefix}*{PendingSuffix}")
                .Where(pending => IsOwnedPendingName(Path.GetFileName(pending), prefix))
                .Take(MaximumAbandonedWrites + 1)
                .ToArray();
            bool cleaned = ownedWrites.Length <= MaximumAbandonedWrites;
            foreach (var pending in ownedWrites.Take(MaximumAbandonedWrites))
            {
                cleaned &= TryDeleteFile(pending);
            }

            return TryCleanLegacyPending(file + PendingSuffix) && cleaned;
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            return false;
        }
    }

    private static bool IsOwnedPendingName(string name, string prefix) =>
        name.Length == prefix.Length + 32 + PendingSuffix.Length &&
        name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(PendingSuffix, StringComparison.Ordinal) &&
        Guid.TryParseExact(name.AsSpan(prefix.Length, 32), "N", out _);

    private static bool TryCleanLegacyPending(string legacy)
    {
        try
        {
            // The old fixed name may belong to another program. Require a recognised
            // history envelope and never follow a link when checking it.
            if ((File.GetAttributes(legacy) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                return true;

            LocalHistoryPath.EnsureLocalFile(legacy);
            using (var input = OpenExisting(legacy))
            {
                if (input is null)
                    return true;

                ReadSavedSamples(input, legacyOnly: true);
            }

            return TryDeleteFile(legacy);
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            // Until valid history was read, ownership of this old fixed name is unknown.
            return true;
        }
    }

    private static bool TryDeleteFile(string pending)
    {
        try
        {
            LocalHistoryPath.EnsureLocalFile(pending);
            File.Delete(pending);
            return true;
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            return false;
        }
    }

    private static bool IsStorageException(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or SecurityException or JsonException or
            InvalidDataException or ArgumentException or NotSupportedException or WaitHandleCannotBeOpenedException;

    private sealed record HistoryFile(int Version, IReadOnlyList<HistorySample> Samples);
}
