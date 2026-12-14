namespace AIQuotaBar.App.Settings;

using System.Text.Json.Serialization;
using AIQuotaBar.App.Platform;
using AIQuotaBar.App.Themes;
using AIQuotaBar.App.Providers;

public enum AlertMute { Resume, OneHour, TwoHours, UntilRestart }
public enum TrayIconStyle { HealthBars, LowestPercent, PinnedProviderPercent }
public enum WidgetTextScale { Compact, Standard, Large }

public sealed partial class AppSettings
{
    public Dictionary<string, int> ProviderLowQuotaThresholds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public TrayIconStyle TrayIconStyle { get; set; } = TrayIconStyle.HealthBars;
    public string? PinnedTrayProviderId { get; set; }
    public WidgetTextScale WidgetTextScale { get; set; } = WidgetTextScale.Standard;
    public bool WarnBeforeBankedResetExpires { get; set; } = true;
    public Dictionary<string, DateTimeOffset> WarnedResetExpiries { get; set; } = [];
    public bool PredictiveAlertsEnabled { get; set; } = true;
    public bool ShowMiniSparklines { get; set; } = true;
    public bool ShowInlinePaceBadges { get; set; } = true;
    public bool ShowGlanceStrip { get; set; } = true;
    public int? SavedQuotaReservePercent { get; set; }
    public string? SavedQuotaReserveProvider { get; set; }
    public string? SavedQuotaReserveWindow { get; set; }
    public bool GhostModeEnabled { get; set; }
    public bool GlobalHotkeyEnabled { get; set; }
    public HotkeyPreset GlobalHotkeyPreset { get; set; }
    public AppThemeMode Theme { get; set; } = AppThemeMode.Dark;
    public DateTimeOffset? AlertsMutedUntilUtc { get; set; }
    [JsonIgnore] public bool AlertsMutedUntilRestart { get; private set; }

    internal int EffectiveThreshold(string provider, bool pro) =>
        pro ? ProviderLowQuotaThresholds.GetValueOrDefault(provider, LowQuotaThresholdPercent) : 10;

    internal bool AlertsMuted(DateTimeOffset now) => AlertsMutedUntilRestart || AlertsMutedUntilUtc > now;
    internal void SetMute(AlertMute mute, DateTimeOffset now)
    {
        AlertsMutedUntilRestart = mute == AlertMute.UntilRestart;
        AlertsMutedUntilUtc = mute switch
        {
            AlertMute.OneHour => now.ToUniversalTime().AddHours(1),
            AlertMute.TwoHours => now.ToUniversalTime().AddHours(2),
            _ => null
        };
    }

    internal static bool CanSaveQuotaReserveWindow(string? providerId, string? windowId) =>
        providerId == "codex" && windowId is ("primary" or "secondary") ||
        ProviderCatalog.All.Any(p => p.Id == providerId && p.KnownQuotaWindows.Any(w => w.Id == windowId));

    private void NormalizePowerOptions()
    {
        WarnedResetExpiries = (WarnedResetExpiries ?? []).Where(entry =>
            entry.Key.Length == 64 && entry.Key.All(Uri.IsHexDigit) && entry.Value > DateTimeOffset.UtcNow)
            .ToDictionary();
        var valid = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var descriptor in ProviderCatalog.All)
            foreach (var entry in ProviderLowQuotaThresholds ?? [])
                if (string.Equals(entry.Key, descriptor.Id, StringComparison.OrdinalIgnoreCase) &&
                    entry.Value is 5 or 10 or 15 or 20 or 30)
                    valid[descriptor.Id] = entry.Value;
        ProviderLowQuotaThresholds = valid;
        if (SavedQuotaReservePercent is not (10 or 15 or 20 or 25 or 30 or 40 or 50 or 60 or 75) ||
            !CanSaveQuotaReserveWindow(SavedQuotaReserveProvider, SavedQuotaReserveWindow))
        {
            SavedQuotaReservePercent = null;
            SavedQuotaReserveProvider = null;
            SavedQuotaReserveWindow = null;
        }
        if (!Enum.IsDefined(GlobalHotkeyPreset)) GlobalHotkeyPreset = HotkeyPreset.CtrlAltQ;
        if (!Enum.IsDefined(Theme)) Theme = AppThemeMode.Dark;
        if (!Enum.IsDefined(TrayIconStyle)) TrayIconStyle = TrayIconStyle.HealthBars;
        if (!Enum.IsDefined(WidgetTextScale)) WidgetTextScale = WidgetTextScale.Standard;
        PinnedTrayProviderId = ProviderCatalog.All.FirstOrDefault(provider =>
            string.Equals(provider.Id, PinnedTrayProviderId?.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;
        if (TrayIconStyle == TrayIconStyle.PinnedProviderPercent && PinnedTrayProviderId == null)
            TrayIconStyle = TrayIconStyle.LowestPercent;
    }
}
