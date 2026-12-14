namespace AIQuotaBar.Providers.ClaudeCode;

using System.Globalization;
using System.Text.Json;
using AIQuotaBar.Core.Models;

/// <summary>Reads the user-configured Claude Code statusLine cache. It never accesses Claude credentials.</summary>
public static class ClaudeStatusLineReader
{
    public static readonly TimeSpan MaximumAge = TimeSpan.FromHours(2);
    public const int MaximumCacheBytes = 64 * 1024;
    public const string CacheFileName = "claude-statusline.json";
    private const string ConnectMessage = "Connect Claude Code live quota via Status Line in Settings";

    public static string GetDefaultCachePath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIQuotaBar", CacheFileName);

    public static ProviderSnapshot Read(string? path = null, string? plan = null, DateTimeOffset? now = null)
    {
        path ??= GetDefaultCachePath();
        try
        {
            if (string.IsNullOrWhiteSpace(path))
                return Empty(ProviderStatus.Unavailable, ConnectMessage, plan);

            var fullPath = Path.GetFullPath(path);
            if (ContainsReparsePoint(fullPath))
                return Empty(ProviderStatus.Unavailable, "Claude Code Status Line cache path is not supported", plan);
            if (!File.Exists(fullPath))
                return Empty(ProviderStatus.Unavailable, ConnectMessage, plan);

            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > MaximumCacheBytes)
                return Empty(ProviderStatus.Unavailable, "Claude Code Status Line cache is too large", plan);

            var bytes = new byte[MaximumCacheBytes + 1];
            var length = 0;
            while (length < bytes.Length)
            {
                var read = stream.Read(bytes, length, bytes.Length - length);
                if (read == 0) break;
                length += read;
            }
            if (length > MaximumCacheBytes)
                return Empty(ProviderStatus.Unavailable, "Claude Code Status Line cache is too large", plan);

            using var document = JsonDocument.Parse(bytes.AsMemory(0, length));
            var root = document.RootElement;
            if (!TryGet(root, "rate_limits", out var limits) ||
                !TryGet(root, "updated_at", out var updatedElement) || !TryTimestamp(updatedElement, out var updatedAt))
                return Empty(ProviderStatus.Unavailable, "Claude Code Status Line data is invalid", plan);

            var windows = new List<QuotaWindow>(2);
            if (TryWindow(limits, "five_hour", "5-Hour", TimeSpan.FromHours(5), out var fiveHour))
                windows.Add(fiveHour);
            if (TryWindow(limits, "seven_day", "Weekly", TimeSpan.FromDays(7), out var weekly))
                windows.Add(weekly);
            if (windows.Count == 0)
                return Empty(ProviderStatus.Unavailable, "Claude Code Status Line data is invalid", plan);

            string? modelName = null;
            if (TryGet(root, "model", out var model) && TryGet(model, "display_name", out var displayName) && displayName.ValueKind == JsonValueKind.String)
                modelName = displayName.GetString();

            var current = now ?? DateTimeOffset.UtcNow;
            var stale = updatedAt > current || current - updatedAt > MaximumAge;
            return new ProviderSnapshot(
                providerId: "claude-code", providerDisplayName: "Claude Code",
                status: stale ? ProviderStatus.Unavailable : ProviderStatus.Available,
                statusMessage: stale ? "Claude Code Status Line data is stale; refresh Claude Code to update it" : null,
                accountPlan: modelName ?? plan, timestamp: updatedAt, windows: windows);
        }
        catch (FileNotFoundException) { return Empty(ProviderStatus.Unavailable, ConnectMessage, plan); }
        catch (DirectoryNotFoundException) { return Empty(ProviderStatus.Unavailable, ConnectMessage, plan); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or System.Security.SecurityException)
        { return Empty(ProviderStatus.Unavailable, "Claude Code Status Line data could not be read", plan); }
    }

    private static bool ContainsReparsePoint(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root) || (OperatingSystem.IsWindows() &&
            (root.Length != 3 || new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram)))) return true;
        var current = root;
        foreach (var segment in fullPath[root.Length..].Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (!File.Exists(current) && !Directory.Exists(current)) continue;
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
        }
        return false;
    }

    private static ProviderSnapshot Empty(ProviderStatus status, string message, string? plan) => new(
        providerId: "claude-code", providerDisplayName: "Claude Code", status: status, statusMessage: message, accountPlan: plan);

    private static bool TryWindow(JsonElement limits, string key, string label, TimeSpan duration, out QuotaWindow window)
    {
        window = null!;
        if (!TryGet(limits, key, out var element) || !TryGet(element, "used_percentage", out var usedElement) ||
            !TryNumber(usedElement, out var used) || !double.IsFinite(used) || used is < 0 or > 100 ||
            !TryGet(element, "resets_at", out var resetElement) || !TryTimestamp(resetElement, out var reset)) return false;
        window = new QuotaWindow(key == "five_hour" ? "session-5h" : "weekly-all", label, used, duration, reset,
            used >= 100 ? QuotaWindowStatus.Exhausted : QuotaWindowStatus.Active);
        return true;
    }

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        value = default;
        if (element.ValueKind != JsonValueKind.Object) return false;
        foreach (var property in element.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) { value = property.Value; return true; }
        return false;
    }

    private static bool TryNumber(JsonElement element, out double value)
    {
        if (element.ValueKind == JsonValueKind.Number) return element.TryGetDouble(out value);
        value = default;
        return element.ValueKind == JsonValueKind.String && double.TryParse(element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryTimestamp(JsonElement element, out DateTimeOffset value)
    {
        value = default;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var seconds))
        {
            try { value = DateTimeOffset.FromUnixTimeSeconds(seconds); return true; }
            catch (ArgumentOutOfRangeException) { return false; }
        }
        return element.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(element.GetString(), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value);
    }
}
