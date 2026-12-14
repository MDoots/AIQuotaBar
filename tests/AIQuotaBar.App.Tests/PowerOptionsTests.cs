using System.IO;
using AIQuotaBar.App.Layout;
using AIQuotaBar.App.Monetization;
using AIQuotaBar.App.Platform;
using AIQuotaBar.App.Pro;
using AIQuotaBar.App.Settings;
using AIQuotaBar.App.Tray;
using AIQuotaBar.App.ViewModels;
using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.App.Tests;

public class PowerOptionsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static BurnRateMetrics Fast => new(80, TimeSpan.FromMinutes(24), 0, true, TimeSpan.FromMinutes(20));

    [Fact]
    public void FastBurnHonoursMarginThresholdRecoveryAndReset()
    {
        var evaluator = new QuotaNotificationEvaluator();
        var row = new QuotaObservation("codex", "Codex", "primary", "Primary", 40, Reset: Now.AddHours(1), ObservedAt: Now);
        QuotaNotification? Evaluate(QuotaObservation value, bool pro = true) =>
            evaluator.Evaluate([value], threshold: 20, now: Now, predictive: pro);
        Assert.Null(Evaluate(row));
        var fast = row with { Pace = Fast, ObservedAt = Now.AddMinutes(1) };
        Assert.Null(Evaluate(fast, false));
        Assert.Null(Evaluate(fast with { Pace = Fast with { DepletionMarginBeforeReset = TimeSpan.FromMinutes(14) } }));
        Assert.Equal(QuotaNotificationType.PredictiveDepletion, Evaluate(fast)!.Type);
        Assert.Null(Evaluate(fast));
        Assert.Null(Evaluate(fast with { ObservedAt = Now.AddMinutes(2), Pace = Fast with { WillDepleteBeforeReset = false } }));
        fast = fast with { ObservedAt = Now.AddMinutes(3) };
        Assert.Equal(QuotaNotificationType.PredictiveDepletion, Evaluate(fast)!.Type);
        Assert.Equal(QuotaNotificationType.PredictiveDepletion, Evaluate(fast with { Reset = Now.AddHours(2) })!.Type);
        Assert.Equal(QuotaNotificationType.LowQuota, Evaluate(fast with { RemainingPercent = 12 })!.Type);
    }

    [Fact]
    public void MuteRecordsCrossingOnceAndExpiresWithPerProviderThresholds()
    {
        var evaluator = new QuotaNotificationEvaluator();
        var settings = new AppSettings { ProviderLowQuotaThresholds = new() { ["codex"] = 20, ["invalid"] = 11 } };
        settings.NormalizeVisibilityDictionaries();
        Assert.Single(settings.ProviderLowQuotaThresholds);
        Assert.Equal(10, settings.EffectiveThreshold("codex", false));
        var events = new List<(QuotaNotificationType, bool)>();
        evaluator.ActivityOccurred += (kind, muted) => events.Add((kind, muted));
        var row = new QuotaObservation("codex", "Codex", "primary", "Primary", 21);
        QuotaNotification? Evaluate(double value, DateTimeOffset now) => evaluator.Evaluate([row with { RemainingPercent = value }],
            providerThreshold: id => settings.EffectiveThreshold(id, true), muted: settings.AlertsMuted(now));
        Assert.Null(Evaluate(21, Now));
        settings.SetMute(AlertMute.OneHour, Now);
        Assert.Null(Evaluate(18, Now));
        Assert.Equal((QuotaNotificationType.LowQuota, true), Assert.Single(events));
        Assert.Null(Evaluate(17, Now.AddHours(1)));
        Assert.Equal(QuotaNotificationType.QuotaExhausted, Evaluate(0, Now.AddHours(1))!.Type);
        settings.SetMute(AlertMute.UntilRestart, Now);
        var restored = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
        Assert.False(restored.AlertsMuted(Now));
        settings.SetMute(AlertMute.TwoHours, Now);
        Assert.True(settings.AlertsMuted(Now.AddMinutes(119)));
        settings.SetMute(AlertMute.Resume, Now);
        Assert.False(settings.AlertsMuted(Now));
    }

    [Fact]
    public void ActivityRoundTripsAtomicallyCapsAt100AndRejectsUntrustedText()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "activity.json");
            File.WriteAllText(path, "{");
            var store = new ActivityLogStorage(path);
            Assert.Empty(store.Entries);
            Assert.NotNull(store.Status);
            for (int i = 0; i < 102; i++) store.Add(QuotaNotificationType.LowQuota, i == 101, Now.AddMinutes(i));
            var saved = new ActivityLogStorage(path);
            Assert.Equal(100, saved.Entries.Count);
            Assert.Equal(Now.AddMinutes(2), saved.Entries[^1].TimestampUtc);
            Assert.Contains("(muted)", saved.Entries[0].Message);
            Assert.Single(folder.GetFiles());
            File.WriteAllText(path, File.ReadAllText(path).Replace("Low quota warning", "private@example.invalid"));
            Assert.Empty(new ActivityLogStorage(path).Entries);
            saved.Clear();
            Assert.Empty(saved.Entries);
            Assert.False(File.Exists(path));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void HotkeyConflictsRebindAndDisposeOnlyOwnedRegistration()
    {
        int attempts = 0, released = 0;
        using var keys = new GlobalHotkeyManager((mods, key) => ++attempts > 1, () => released++, () => { });
        keys.Configure(true, HotkeyPreset.CtrlAltQ);
        Assert.Contains("already in use", keys.Status);
        keys.Configure(true, HotkeyPreset.CtrlShiftQ);
        keys.Configure(true, HotkeyPreset.CtrlShiftQ);
        Assert.Equal(2, attempts);
        keys.Configure(true, HotkeyPreset.WinAltQ);
        keys.Dispose();
        keys.Dispose();
        Assert.Equal(2, released);
        Assert.False(GhostMode.Allowed(true, false, WidgetDockMode.Floating, false));
        Assert.False(GhostMode.Allowed(true, true, WidgetDockMode.Top, false));
        Assert.False(GhostMode.Allowed(true, true, WidgetDockMode.Floating, true));
        Assert.True(GhostMode.Allowed(true, true, WidgetDockMode.Floating, false));
    }

    [Fact]
    public void FreePreviewsAndSampleKeepEveryLiveProOptionAndFileIsolated()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var prefs = new AppSettings { LowQuotaThresholdPercent = 20 };
            var manager = new SettingsManager(Path.Combine(folder.FullName, "settings.json"));
            using var widget = new WidgetViewModel(Array.Empty<ProviderSectionViewModel>());
            using var settings = new SettingsViewModel(prefs, manager, widget);
            using var vm = new WorkspaceViewModel(widget, prefs, manager, ProEntitlements.Create(false, () => null));
            Assert.True(vm.ShowPreview);
            Assert.Contains("10%", settings.EffectiveThresholdSummary);
            vm.Threshold = 30;
            vm.ProviderThresholds[0].Choice = "5%";
            vm.Ghost = true;
            Assert.False(prefs.GhostModeEnabled);
            int balloons = 0;
            vm.TestAlertRequested += () => balloons++;
            vm.TrySample();
            vm.SetMute(AlertMute.OneHour);
            vm.TestAlert();
            vm.ProviderThresholds[0].Choice = "30%";
            vm.InlinePace = false;
            vm.ClearActivity();
            Assert.Empty(vm.Activity);
            vm.Live();
            Assert.True(vm.ShowPreview);
            Assert.Empty(vm.Export(true));
            Assert.Empty(prefs.ProviderLowQuotaThresholds);
            Assert.True(prefs.ShowInlinePaceBadges);
            Assert.Equal(20, prefs.LowQuotaThresholdPercent);
            Assert.Empty(folder.GetFileSystemInfos());
            Assert.Equal(0, balloons);
            vm.TestAlert();
            Assert.Equal(1, balloons);
            widget.ApplyPowerSettings(true);
            prefs.ProviderLowQuotaThresholds["codex"] = 5;
            Assert.Contains("20%", settings.EffectiveThresholdSummary);
            Assert.Contains("1 provider", settings.EffectiveThresholdSummary);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void AgendaFiltersUsingProviderThreshold()
    {
        var snapshot = new ProviderSnapshot("codex", "Codex", ProviderStatus.Available,
            windows: [new("primary", "Primary", 85, null, Now.AddHours(1))]);
        var agenda = ResetAgenda.Create([new(snapshot), new(snapshot with { ProviderId = "antigravity" })], Now,
            providerThreshold: id => id == "codex" ? 20 : 10);
        Assert.Equal("codex", Assert.Single(agenda.Upcoming).ProviderId);
    }
}
