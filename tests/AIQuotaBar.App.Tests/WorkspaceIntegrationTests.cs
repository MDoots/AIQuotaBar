namespace AIQuotaBar.App.Tests;

using System.Drawing;
using System.IO;
using System.Runtime.ExceptionServices;
using AIQuotaBar.App.Monetization;
using AIQuotaBar.App.Platform;
using AIQuotaBar.App.Pro;
using AIQuotaBar.App.Providers;
using AIQuotaBar.App.Settings;
using AIQuotaBar.App.ViewModels;
using AIQuotaBar.App.Views;
using AIQuotaBar.Core.Interfaces;
using AIQuotaBar.Core.Models;

public class WorkspaceIntegrationTests
{
    private sealed class Provider(string id) : IUsageProvider
    {
        public string Id => id;
        public string DisplayName => id;
        public int Calls;
        public ProviderSnapshot Snapshot = new(id, id, ProviderStatus.Available);
        public Task<ProviderSnapshot> GetUsageAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Snapshot);
        }
    }

    [Fact]
    public async Task CardRefreshPollsOnlyTheSelectedProviderAndMeasuresLatency()
    {
        var first = new Provider("codex");
        var second = new Provider("antigravity");
        using var widget = new WidgetViewModel([new ProviderSectionViewModel(first, TimeSpan.FromMinutes(1)),
            new ProviderSectionViewModel(second, TimeSpan.FromMinutes(1))]);
        await widget.RefreshProviderAsync("antigravity");
        Assert.Equal(0, first.Calls);
        Assert.Equal(1, second.Calls);
        Assert.NotNull(widget.Providers[1].LastRefreshLatencyMilliseconds);
        Assert.Contains("ms", widget.Providers[1].LastPollText);
    }

    [Theory]
    [InlineData(96, 1920)]
    [InlineData(144, 1280)]
    [InlineData(192, 960)]
    [InlineData(240, 768)]
    public void PerMonitorWorkAreasClampInDips(int dpi, int width)
    {
        var primary = PositionHelper.ToDipWorkArea(new Rectangle(0, 0, 1920, 1080), (uint)dpi, (uint)dpi);
        var secondary = PositionHelper.ToDipWorkArea(new Rectangle(-2560, 0, 2560, 1440), 192, 192);
        Assert.Equal(width, primary.Width);
        Assert.Equal((-900d, 20d), PositionHelper.EnsureWindowVisible(-900, 20, 300, 160, () => [secondary, primary], () => primary));
        Assert.Equal((width - 324d, 24d), PositionHelper.EnsureWindowVisible(-900, 20, 300, 160, () => [primary], () => primary));
    }

    [Fact]
    public void OverlappingDipRangesRestoreToTheSavedPhysicalMonitorOrRecoverOnPrimary()
    {
        var anchor = new FloatingMonitorAnchor("right", 30, 80);
        var right = new Rectangle(1920, 0, 2560, 1440);
        Assert.Equal(new Point(1980, 160), PositionHelper.ResolveAnchor(anchor, "right", right, 192, 192, 300, 160));
        var primary = new Rectangle(0, 0, 1920, 1080);
        Assert.Equal(new Point(1596, 24), PositionHelper.ResolveAnchor(anchor, "primary", primary, 96, 96, 300, 160));
    }

    [Fact]
    public void DefaultHistoryAndSettingsUseLocalApplicationData()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIQuotaBar");
        var manager = new SettingsManager();
        Assert.Equal(Path.Combine(folder, "history.json"), manager.HistoryFilePath);
        Assert.Equal(Path.Combine(folder, "settings.json"), manager.SettingsFilePath);
    }

    [Fact]
    public void SecondInstanceSignalsPrimaryAndDisposalAllowsRelaunch()
    {
        using var wake = new ManualResetEventSlim();
        var id = Guid.NewGuid().ToString("N");
        using (var primary = new SingleInstanceGuard(wake.Set, id))
        using (var secondary = new SingleInstanceGuard(() => { }, id))
        {
            Assert.True(primary.IsPrimary);
            Assert.False(secondary.IsPrimary);
            Assert.True(wake.Wait(TimeSpan.FromSeconds(3)));
        }
        using var replacement = new SingleInstanceGuard(() => { }, id);
        Assert.True(replacement.IsPrimary);
    }

    [Fact]
    public async Task HiddenProviderSkipsPollingAndUnhideRefreshesOnce()
    {
        var provider = new Provider("codex");
        using var widget = new WidgetViewModel(provider);
        var settings = new AppSettings();
        settings.SetProviderVisible("codex", false);
        widget.UpdateVisibility(settings);
        await widget.RefreshAllAsync();
        Assert.Equal(0, provider.Calls);
        settings.SetProviderVisible("codex", true);
        widget.UpdateVisibility(settings);
        widget.UpdateVisibility(settings);
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public void PostResetRefreshIsOncePerWindowBoundary()
    {
        var provider = new Provider("codex");
        using var widget = new WidgetViewModel(provider);
        var now = DateTimeOffset.UtcNow;
        void Read(DateTimeOffset reset)
        {
            provider.Snapshot = new("codex", "Codex", ProviderStatus.Available,
                windows: [new("codex_primary", "Short", 100, TimeSpan.FromHours(5), reset)]);
            widget.Providers[0].ApplySnapshot(provider.Snapshot);
        }
        Read(now);
        Assert.Equal(now.AddSeconds(8), widget.ScheduleResets(now, true));
        Assert.Equal(0, provider.Calls);
        widget.ScheduleResets(now.AddSeconds(8), true);
        widget.ScheduleResets(now.AddSeconds(30), true);
        Assert.Equal(1, provider.Calls);
        Read(now.AddHours(5));
        widget.ScheduleResets(now.AddHours(5).AddSeconds(8), true);
        Assert.Equal(2, provider.Calls);
    }

    [Fact]
    public void FreeAndSampleShareNoPersistentHistoryOrLiveAlertSettings()
    {
        var folder = Directory.CreateTempSubdirectory("AIQuotaBar-sample-");
        try
        {
            var settings = new AppSettings();
            using var widget = new WidgetViewModel(new Provider("codex"));
            var manager = new SettingsManager(Path.Combine(folder.FullName, "settings.json"));
            using var vm = new WorkspaceViewModel(widget, settings, manager, ProEntitlements.Create(false, () => null));
            Assert.False(vm.CanExplore);
            Assert.Equal("Free Edition", vm.Banner);
            Assert.False(vm.DevOverride);
            Assert.Empty(vm.Vault);
            vm.TrySample();
            Assert.True(vm.IsSample);
            Assert.False(vm.IsPro);
            Assert.StartsWith("SAMPLE PREVIEW", vm.SampleBanner);
            Assert.Equal(2, vm.ReadyCredits);
            Assert.Equal(2, vm.Vault.Count);
            Assert.Single(vm.Vault, r => r.UseSoon);
            vm.RangeDays = 30;
            Assert.Equal(TimeSpan.FromDays(30), vm.Range);
            Assert.NotEmpty(vm.Schedule);
            vm.Threshold = 30;
            vm.Advance();
            vm.Advance();
            Assert.Contains(vm.Schedule, r => r.Window.RemainingPercent == 98);
            Assert.Contains(vm.Schedule, r => r.Window.RemainingPercent == 0);
            Assert.NotEmpty(vm.Series);
            Assert.NotEmpty(vm.Activity);
            Assert.False(vm.CanExport);
            vm.ClearHistory();
            Assert.Empty(vm.Series);
            vm.Live();
            Assert.Empty(vm.Schedule);
            Assert.Empty(vm.Series);
            Assert.Empty(vm.Activity);
            Assert.Equal(10, settings.LowQuotaThresholdPercent);
            Assert.Empty(folder.GetFileSystemInfos());
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReserveCheckIsFreeAndOnlyProSavesItAgainstLiveQuota(bool pro)
    {
        var folder = Directory.CreateTempSubdirectory("AIQuotaBar-reserve-");
        try
        {
            var settings = new AppSettings();
            using var widget = new WidgetViewModel(new Provider("codex"));
            widget.UpdateVisibility(settings);
            var manager = new SettingsManager(Path.Combine(folder.FullName, "settings.json"));
            using var vm = new WorkspaceViewModel(widget, settings, manager, ProEntitlements.Create(false, () => pro ? "1" : null));
            var now = DateTimeOffset.UtcNow;
            widget.Providers[0].ApplySnapshot(new("codex", "Codex", ProviderStatus.Available, timestamp: now.AddSeconds(-1),
                windows: [new("secondary", "Weekly", 72, TimeSpan.FromDays(7), now.AddDays(1))]));
            Assert.Contains("8 points", vm.ReserveResult);
            Assert.Equal(pro, vm.CanSaveReserve);
            vm.SaveReserve();
            Assert.Equal(pro ? (int?)20 : null, manager.Load().SavedQuotaReservePercent);
            vm.TrySample();
            Assert.False(vm.CanSaveReserve);
            vm.ReservePercent = 50;
            vm.Live();
            Assert.Equal(20, vm.ReservePercent);
            widget.Providers[0].ApplySnapshot(new("codex", "Codex", ProviderStatus.Timeout));
            Assert.Contains("No current quota", vm.ReserveResult);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ProUsesWidgetSnapshotsAndPersistsOnlyLocalHistoryAndOptions()
    {
        var folder = Directory.CreateTempSubdirectory("AIQuotaBar-pro-");
        try
        {
            var settings = new AppSettings();
            var provider = new Provider("codex");
            using var widget = new WidgetViewModel(provider);
            widget.UpdateVisibility(settings);
            var manager = new SettingsManager(Path.Combine(folder.FullName, "settings.json"));
            using var vm = new WorkspaceViewModel(widget, settings, manager, ProEntitlements.Create(false, () => "1"));
            var snapshot = new ProviderSnapshot("codex", "Codex", ProviderStatus.Available,
                windows: [new("codex_primary", "Short", 20, TimeSpan.FromHours(5), DateTimeOffset.UtcNow.AddHours(1))]);
            widget.Providers[0].ApplySnapshot(snapshot);
            Assert.Single(vm.Schedule);
            Assert.True(vm.CanExport);
            Assert.True(vm.DevOverride);
            Assert.Equal("Pro (Dev Override)", vm.Banner);
            Assert.Contains("Surplus", widget.Providers[0].AllWindows[0].TooltipText);
            Assert.True(File.Exists(Path.Combine(folder.FullName, "history.json")));
            vm.Threshold = 20;
            vm.SurplusAlerts = true;
            vm.IdleOpacity = .65;
            vm.Cadence = RefreshCadencePreset.Fast;
            var saved = manager.Load();
            Assert.Equal(20, saved.LowQuotaThresholdPercent);
            Assert.True(saved.SurplusReminderEnabled);
            Assert.Equal(.65, widget.IdleOpacity);
            Assert.Equal(TimeSpan.FromSeconds(30), WidgetViewModel.IntervalFor(TimeSpan.FromSeconds(40), saved.RefreshCadencePreset));
            Assert.Equal(TimeSpan.FromMinutes(4), WidgetViewModel.IntervalFor(TimeSpan.FromMinutes(2), RefreshCadencePreset.LowPower));
            widget.ApplyPowerSettings(false);
            Assert.Equal(1, widget.IdleOpacity);
            Assert.Equal(0, provider.Calls);
            vm.ClearHistory();
            Assert.False(File.Exists(Path.Combine(folder.FullName, "history.json")));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void LiveProShowsMultiHourRunoutAndSafePaceWhileFreeKeepsJustTheResetBadge()
    {
        var folder = Directory.CreateTempSubdirectory("AIQuotaBar-widget-insights-");
        try
        {
            foreach (bool pro in new[] { false, true })
            {
                var provider = new Provider("codex");
                using var widget = new WidgetViewModel(provider);
                var settings = new AppSettings();
                widget.UpdateVisibility(settings);
                using var vm = new WorkspaceViewModel(widget, settings, new SettingsManager(Path.Combine(folder.FullName, "settings.json")),
                    ProEntitlements.Create(false, () => pro ? "1" : null));
                var now = DateTimeOffset.UtcNow;
                var section = widget.Providers[0];
                foreach (var (offset, used) in new[] { (-31, 10), (-1, 16) })
                {
                    section.ApplySnapshot(new("codex", "Codex", ProviderStatus.Available, timestamp: now.AddMinutes(offset),
                        windows: [new("primary", "Session", used, TimeSpan.FromHours(5), now.AddHours(4)),
                                  new("secondary", "Weekly", used, TimeSpan.FromDays(7), now.AddDays(2))],
                        reportedAvailableBankedResets: 2));
                }
                Assert.Equal("⚡ 2 resets", section.BankedResetLabel);
                Assert.Equal(pro, section.AllWindows[0].ShowTrend);
                Assert.Equal(pro, section.AllWindows[1].ShowBadge);
                Assert.Equal(pro, vm.ShowVault);
                Assert.Empty(vm.Vault); // A provider count can arrive before individual credit details.
                if (!pro) { Assert.Empty(widget.Glance); continue; }
                Assert.Equal("−12%/hr · safe", section.AllWindows[0].Badge);
                Assert.Equal("~7h left", section.AllWindows[1].Badge);
                Assert.Contains("2 banked resets", widget.Glance);
                vm.Sparklines = false;
                Assert.False(section.AllWindows[0].ShowTrend);
            }
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void SettingsReflectSnapshotsOrderAndExternalControlsAndOnlyCopyAllowlistedMetadata()
    {
        var folder = Directory.CreateTempSubdirectory("AIQuotaBar-settings-");
        try
        {
            var settings = new AppSettings();
            var manager = new SettingsManager(Path.Combine(folder.FullName, "settings.json"));
            var codex = new ProviderSectionViewModel(new Provider("codex"), TimeSpan.FromMinutes(1));
            var claude = new ProviderSectionViewModel(new Provider("claude-code"), TimeSpan.FromMinutes(1));
            using var widget = new WidgetViewModel([codex, claude]);
            using var vm = new SettingsViewModel(settings, manager, widget);
            var item = vm.Providers[0];
            item.Windows[0].IsVisible = false;
            codex.ApplySnapshot(new("codex", "private fixture", ProviderStatus.Available, windows:
                [new("codex_primary", "Short", 20, null, null), new("new-window", "More", 50, null, null)]));
            Assert.Equal(2, item.Windows.Count);
            Assert.False(item.Windows[0].IsVisible);
            Assert.False(settings.IsQuotaWindowVisible("codex", "primary"));
            claude.ApplySnapshot(new("claude-code", "Claude", ProviderStatus.Unavailable, "Automatic quota is unavailable"));
            Assert.Equal("Signed in · Auth only", vm.ProviderSetupItems.Single(i => i.ProviderId == "claude-code").StatusLabel);
            vm.MoveProvider(vm.Providers[1], -1);
            Assert.Equal("claude-code", widget.VisibleProviders[0].ProviderId);
            Assert.Equal("claude-code", manager.Load().ProviderOrder[0]);
            codex.ApplySnapshot(new("codex", "private fixture", ProviderStatus.Available, "untrusted diagnostic content"));
            Assert.Equal("Connected · No finite quota", vm.ProviderSetupItems.Single(i => i.ProviderId == "codex").StatusLabel);
            widget.AutoHideDockedBar = false;
            widget.IsAlwaysOnTop = false;
            Assert.False(vm.AutoHideDockedBar);
            Assert.False(vm.IsAlwaysOnTop);
            var diagnostics = vm.Diagnostics(true);
            Assert.Contains("Microsoft Store", diagnostics);
            Assert.DoesNotContain("private fixture", diagnostics);
            Assert.DoesNotContain("untrusted", diagnostics);
            Assert.DoesNotContain(Path.DirectorySeparatorChar.ToString(), diagnostics);
            Assert.DoesNotContain("@", diagnostics);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void SampleSessionsAndTimelinesStaySeparateFromTheFreeWidget()
    {
        using var widget = new WidgetViewModel(Array.Empty<ProviderSectionViewModel>());
        using var workspace = new WorkspaceViewModel(widget, new(), new(), ProEntitlements.Create(false, () => null));
        workspace.StartOrResetSession();
        Assert.True(workspace.SessionActive);
        workspace.EndSession();
        workspace.TrySample();
        workspace.TimelineHorizon = Core.Analytics.TimelineHorizon.Days7;
        Assert.Contains(workspace.TimelineMarkers, m => m.Kind == Core.Analytics.TimelineMarkerKind.BankedResetExpiry);
        workspace.StartOrResetSession();
        Assert.True(workspace.SessionActive);
        workspace.Advance();
        Assert.Contains(workspace.SessionRows, r => r.Delta.BurnPerHour > 0);
        Assert.False(widget.LiveSessionActive);
        workspace.EndSession();
        workspace.Live();
        Assert.Empty(workspace.SessionRows);
        Assert.Empty(workspace.TimelineMarkers);
        Assert.False(widget.StartLiveSessionCommand.CanExecute(null));
    }

    [Fact]
    public void ChangingPrimaryHistoryWindowRestoresAValidComparisonAfterSelectorRefresh()
    {
        using var widget = new WidgetViewModel(Array.Empty<ProviderSectionViewModel>());
        using var vm = new WorkspaceViewModel(widget, new(), new(), ProEntitlements.Create(false, () => null));
        vm.TrySample();
        vm.Compare = true;
        var nextPrimary = Assert.IsType<HistorySeries>(vm.ComparisonSeries);

        // WPF clears SelectedItem when its ItemsSource is replaced.
        vm.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(vm.OtherSeries))
                vm.ComparisonSeries = null;
        };
        vm.SelectedSeriesKey = nextPrimary.Key;
        Assert.Same(nextPrimary, vm.SelectedSeries);

        var comparison = Assert.IsType<HistorySeries>(vm.ComparisonSeries);
        Assert.NotEqual(nextPrimary.Key, comparison.Key);
        Assert.Contains(comparison, vm.OtherSeries);
        var alternative = vm.OtherSeries.First(item => item.Key != comparison.Key);
        vm.ComparisonSeriesKey = alternative.Key;
        Assert.Same(alternative, vm.ComparisonSeries);
        vm.ComparisonSeriesKey = comparison.Key;
        vm.Advance();
        Assert.Equal(nextPrimary.Key, vm.SelectedSeries?.Key);
        Assert.Equal(comparison.Key, vm.ComparisonSeries?.Key);
    }

    [Theory]
    [InlineData("DarkTheme", 600)]
    [InlineData("LightTheme", 420)]
    public void QuotaOverviewRendersWithTheSelectedTheme(string theme, int width)
    {
        OnSta(() =>
        {
            using var widget = new WidgetViewModel(new Provider("codex"));
            var settings = new AppSettings();
            widget.UpdateVisibility(settings);
            using var vm = new WorkspaceViewModel(widget, settings, new(), ProEntitlements.Create(false, () => null));
            var window = new WorkspaceWindow(vm) { Width = width };
            window.Resources.MergedDictionaries.Insert(0, new System.Windows.ResourceDictionary
            {
                Source = new Uri($"/AIQuotaBar;component/Resources/Themes/{theme}.xaml", UriKind.Relative)
            });
            var now = DateTimeOffset.UtcNow;
            widget.Providers[0].ApplySnapshot(new("codex", "Codex", ProviderStatus.Available, timestamp: now.AddSeconds(-1),
                windows: [new("secondary", "Weekly", 72, TimeSpan.FromDays(7), now.AddDays(1))]));
            window.Navigate("codex");
            var root = (System.Windows.FrameworkElement)window.Content;
            root.Measure(new System.Windows.Size(width - 28, 450));
            root.Arrange(new System.Windows.Rect(0, 0, width - 28, 450));
            root.UpdateLayout();
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, 450, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(root);
            var cards = Assert.IsType<System.Windows.Controls.ItemsControl>(window.FindName("ProviderCards"));
            Assert.Single(cards.Items);
            Assert.Same(window.FindResource("TextPrimaryBrush"), cards.Foreground);
            var section = Assert.Single(vm.OverviewWidget.VisibleProviders);
            Assert.Equal("28% left", Assert.Single(section.VisibleWindows).OverviewRemainingText);
            Assert.StartsWith("Quota read", section.LastPollText);
            var support = Assert.IsType<System.Windows.Controls.Button>(window.FindName("SupportButton"));
            var header = Assert.IsType<System.Windows.Controls.Grid>(window.FindName("OverviewHeader"));
            Assert.Contains(support, header.Children.OfType<System.Windows.Controls.Button>());
            Assert.True(support.ActualWidth > 0);
            Assert.InRange(support.TranslatePoint(new System.Windows.Point(0, 0), root).Y, 0, 50);
            Assert.Contains("useful", (string)support.ToolTip);
            Assert.DoesNotContain("saves you time", (string)support.ToolTip);
            Assert.Null(window.FindName("Pages"));
            Assert.False(Assert.IsType<System.Windows.Controls.Expander>(window.FindName("SessionDetails")).IsExpanded);
            window.Close();
        });
    }

    [Fact]
    public void OptionalSupportOpensOnlyTheApprovedUriOnClick()
    {
        OnSta(() =>
        {
            using var widget = new WidgetViewModel(Array.Empty<ProviderSectionViewModel>());
            using var vm = new WorkspaceViewModel(widget, new(), new(), ProEntitlements.Create(false, () => null));
            var opened = new List<Uri>();
            var window = new WorkspaceWindow(vm, opened.Add);
            var button = Assert.IsType<System.Windows.Controls.Button>(window.FindName("SupportButton"));
            Assert.Equal("Support AIQuotaBar", button.Content);
            Assert.Empty(opened);
            button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal(new Uri("https://buymeacoffee.com/mdoots"), Assert.Single(opened));
            window.Close();
        });
    }

    private static void OnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(25)));
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
