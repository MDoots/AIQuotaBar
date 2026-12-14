using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIQuotaBar.App.Settings;

internal static class SettingsBackupService
{
    internal const int MaxBytes = 256 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        MaxDepth = 16,
        WriteIndented = true,
        AllowDuplicateProperties = false
    };

    // These values belong to this installation. In particular a backup must never
    // select an executable to run when the next provider refresh starts.
    private static readonly HashSet<string> LocalOnly =
    [
        nameof(AppSettings.ProviderExecutableOverrides), nameof(AppSettings.StartWithWindows),
        nameof(AppSettings.FloatingAnchor), nameof(AppSettings.WindowLeft), nameof(AppSettings.WindowTop),
        nameof(AppSettings.AlertsMutedUntilUtc), nameof(AppSettings.AlertsMutedUntilRestart),
        nameof(AppSettings.WarnedResetExpiries)
    ];
    private static readonly PropertyInfo[] Preferences = typeof(AppSettings).GetProperties()
        .Where(property => property.SetMethod?.IsPublic == true && !LocalOnly.Contains(property.Name)).ToArray();

    internal static byte[] Export(AppSettings settings)
    {
        var preferences = new JsonObject();
        foreach (var property in Preferences)
            preferences[property.Name] = JsonSerializer.SerializeToNode(property.GetValue(settings), property.PropertyType, Options);
        var document = new JsonObject { ["settingsSchema"] = 1, ["settings"] = preferences };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, Options);
        if (bytes.Length > MaxBytes) throw new InvalidDataException();
        return bytes;
    }

    internal static AppSettings Read(Stream stream, AppSettings current)
    {
        var bytes = new byte[MaxBytes + 1];
        int count = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (count > MaxBytes) throw new InvalidDataException();
        using var document = JsonDocument.Parse(bytes.AsMemory(0, count),
            new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("settingsSchema", out var schema) ||
            schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out int version) || version != 1 ||
            !root.TryGetProperty("settings", out var values) || values.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException();

        // Parse and normalise a detached candidate before writing or applying it.
        var candidate = new AppSettings();
        bool found = false;
        foreach (var property in Preferences)
        {
            if (!values.TryGetProperty(property.Name, out var entry)) continue;
            if (entry.ValueKind == JsonValueKind.Null && property.PropertyType.IsValueType &&
                Nullable.GetUnderlyingType(property.PropertyType) == null) throw new InvalidDataException();
            property.SetValue(candidate, entry.Deserialize(property.PropertyType, Options));
            found = true;
        }
        if (!found) throw new InvalidDataException();
        try { candidate.NormalizeVisibilityDictionaries(); }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("The backup contains conflicting settings.", ex);
        }
        candidate.WidgetWidth = candidate.WidgetWidth is { } width ? Layout.ResponsiveLayoutHelper.ClampWidth(width) : null;
        candidate.WindowLeft = current.WindowLeft;
        candidate.WindowTop = current.WindowTop;
        candidate.FloatingAnchor = current.FloatingAnchor;
        candidate.StartWithWindows = current.StartWithWindows;
        candidate.ProviderExecutableOverrides = current.ProviderExecutableOverrides;
        candidate.AlertsMutedUntilUtc = current.AlertsMutedUntilUtc;
        candidate.WarnedResetExpiries = current.WarnedResetExpiries;
        return candidate;
    }

    internal static void Apply(AppSettings candidate, AppSettings live)
    {
        foreach (var property in Preferences)
            property.SetValue(live, property.GetValue(candidate));
    }
}
