namespace AIQuotaBar.App.Settings;

using AIQuotaBar.App.Layout;

public enum RefreshCadencePreset { Balanced, Fast, LowPower }

public sealed partial class AppSettings
{
    public List<string> ProviderOrder { get; set; } = [];
    public int LowQuotaThresholdPercent { get; set; } = 10;
    public bool RecoveryNotificationsEnabled { get; set; } = true;
    public bool SurplusReminderEnabled { get; set; }
    public double UnfocusedWidgetOpacity { get; set; } = 1;
    public RefreshCadencePreset RefreshCadencePreset { get; set; }

    public FloatingMonitorAnchor? FloatingAnchor { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WidgetWidth { get; set; }
    public bool IsAlwaysOnTop { get; set; } = true;
    public bool IsCompactMode { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public bool LowQuotaNotificationsEnabled { get; set; } = true;
    public WidgetDockMode DockMode { get; set; } = WidgetDockMode.Floating;
    public double DockedHorizontalAnchor { get; set; } = 0.5;
    public bool AutoHideDockedBar { get; set; } = true;

    public Dictionary<string, bool> ProviderVisibility { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, bool> QuotaWindowVisibility { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void NormalizeVisibilityDictionaries()
    {
        NormalizePowerOptions();
        ProviderOrder = (ProviderOrder ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (LowQuotaThresholdPercent is not (5 or 10 or 15 or 20 or 30)) LowQuotaThresholdPercent = 10;
        UnfocusedWidgetOpacity = double.IsFinite(UnfocusedWidgetOpacity) ? Math.Clamp(UnfocusedWidgetOpacity, .6, 1) : 1;
        if (!Enum.IsDefined(RefreshCadencePreset)) RefreshCadencePreset = RefreshCadencePreset.Balanced;
        if (!Enum.IsDefined(typeof(WidgetDockMode), DockMode))
        {
            DockMode = WidgetDockMode.Floating;
        }

        if (double.IsNaN(DockedHorizontalAnchor) || double.IsInfinity(DockedHorizontalAnchor))
        {
            DockedHorizontalAnchor = 0.5;
        }
        else
        {
            DockedHorizontalAnchor = Math.Clamp(DockedHorizontalAnchor, 0.0, 1.0);
        }

        ProviderVisibility = new Dictionary<string, bool>(
            ProviderVisibility ?? Enumerable.Empty<KeyValuePair<string, bool>>(),
            StringComparer.OrdinalIgnoreCase);

        QuotaWindowVisibility = new Dictionary<string, bool>(
            QuotaWindowVisibility ?? Enumerable.Empty<KeyValuePair<string, bool>>(),
            StringComparer.OrdinalIgnoreCase);

        // The named default Codex pool replaces the legacy primary/secondary IDs.
        // Preserve an explicit new preference if it already exists.
        foreach (var window in new[] { "primary", "secondary" })
        {
            if (QuotaWindowVisibility.TryGetValue($"codex:{window}", out var visible))
                QuotaWindowVisibility.TryAdd($"codex:codex_{window}", visible);
        }
    }

    public bool IsProviderVisible(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return true;
        }

        if (ProviderVisibility != null && ProviderVisibility.TryGetValue(providerId, out var isVisible))
        {
            return isVisible;
        }

        return true;
    }

    public bool IsQuotaWindowVisible(string? providerId, string? windowId)
    {
        if (string.IsNullOrWhiteSpace(providerId) || string.IsNullOrWhiteSpace(windowId))
        {
            return true;
        }

        var alias = CodexAlias(providerId, windowId);
        if (alias != null && QuotaWindowVisibility != null)
        {
            if (QuotaWindowVisibility.TryGetValue($"codex:codex_{alias}", out var canonical)) return canonical;
            if (QuotaWindowVisibility.TryGetValue($"codex:{alias}", out var legacy)) return legacy;
        }
        var key = $"{providerId}:{windowId}";
        if (QuotaWindowVisibility != null && QuotaWindowVisibility.TryGetValue(key, out var isVisible))
        {
            return isVisible;
        }

        return true;
    }

    public void SetProviderVisible(string providerId, bool isVisible)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ProviderVisibility ??= new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        ProviderVisibility[providerId] = isVisible;
    }

    public void SetQuotaWindowVisible(string providerId, string windowId, bool isVisible)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(windowId);
        QuotaWindowVisibility ??= new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (CodexAlias(providerId, windowId) is { } alias)
        {
            QuotaWindowVisibility[$"codex:{alias}"] = isVisible;
            QuotaWindowVisibility[$"codex:codex_{alias}"] = isVisible;
            return;
        }
        QuotaWindowVisibility[$"{providerId}:{windowId}"] = isVisible;
    }

    private static string? CodexAlias(string provider, string window) =>
        provider.Equals("codex", StringComparison.OrdinalIgnoreCase) ? window.ToLowerInvariant() switch
        {
            "primary" or "codex_primary" => "primary",
            "secondary" or "codex_secondary" => "secondary",
            _ => null
        } : null;

    public int OrderOf(string provider)
    {
        int index = ProviderOrder.FindIndex(id => string.Equals(id, provider, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? int.MaxValue : index;
    }

    public void ResetVisibilityDefaults()
    {
        ProviderVisibility?.Clear();
        QuotaWindowVisibility?.Clear();
    }
}
