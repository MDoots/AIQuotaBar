namespace AIQuotaBar.App.Providers;

using System.IO;
using AIQuotaBar.App.Pro;
using AIQuotaBar.App.Settings;

public static class ProviderExecutablePathResolver
{
    public const string MissingOverrideMessage = "Configured CLI path not found - check Settings.";
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".cmd", ".bat", ".ps1"
    };

    public static bool TryNormalizeLocalPath(string? candidate, out string normalizedPath)
    {
        normalizedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(candidate)) return false;

        var trimmed = candidate.Trim();
        if (!Path.IsPathFullyQualified(trimmed) || trimmed.StartsWith("\\\\", StringComparison.Ordinal) ||
            trimmed.StartsWith("\\\\?\\", StringComparison.Ordinal) ||
            trimmed.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment == ".."))
            return false;

        try
        {
            var fullPath = LocalHistoryPath.EnsureLocalFile(trimmed);
            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrWhiteSpace(root) || root.Length < 3 || root[1] != ':' || !char.IsLetter(root[0]) ||
                !AllowedExtensions.Contains(Path.GetExtension(fullPath)) || !File.Exists(fullPath))
                return false;

            if (Path.GetExtension(fullPath) is { } extension &&
                (extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || extension.Equals(".bat", StringComparison.OrdinalIgnoreCase)) &&
                fullPath.IndexOfAny("%!&|<>^()\"\r\n".ToCharArray()) >= 0)
                return false;

            normalizedPath = fullPath;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string? GetOverrideError(AppSettings settings, string providerId)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var overrides = settings.ProviderExecutableOverrides;
        if (overrides == null || !overrides.TryGetValue(providerId, out var path)) return null;
        return TryNormalizeLocalPath(path, out _) ? null : MissingOverrideMessage;
    }

    public static string? ResolveExecutablePath(AppSettings settings, string providerId, Func<string?> defaultLocator)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentNullException.ThrowIfNull(defaultLocator);

        var overrides = settings.ProviderExecutableOverrides;
        if (overrides != null && overrides.TryGetValue(providerId, out var overridePath))
            return TryNormalizeLocalPath(overridePath, out var normalizedPath) ? normalizedPath : null;

        return defaultLocator();
    }

    public static bool IsConfiguredScriptOverride(AppSettings settings, string providerId)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var overrides = settings.ProviderExecutableOverrides;
        if (GetOverrideError(settings, providerId) != null || overrides == null || !overrides.TryGetValue(providerId, out var path) || string.IsNullOrWhiteSpace(path)) return false;
        return !Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);
    }
}
