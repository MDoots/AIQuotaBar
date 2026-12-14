namespace AIQuotaBar.App.Tray;

using System.Drawing;
using System.Windows.Forms;
using AIQuotaBar.App.Layout;
using AIQuotaBar.App.Health;
using AIQuotaBar.Core.Utils;
using AIQuotaBar.Core.Analytics;
using AIQuotaBar.App.Settings;
using AIQuotaBar.App.ViewModels;

public sealed class TrayManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _contextMenu;
    private readonly ToolStripMenuItem _showMenuItem;
    private readonly ToolStripMenuItem _statusMenuItem;
    private readonly ToolStripMenuItem _refreshMenuItem;
    private readonly ToolStripMenuItem _settingsMenuItem;
    private readonly ToolStripMenuItem _windowModeMenuItem;
    private readonly ToolStripMenuItem _floatingModeMenuItem;
    private readonly ToolStripMenuItem _dockTopMenuItem;
    private readonly ToolStripMenuItem _dockBottomMenuItem;
    private readonly ToolStripMenuItem _compactModeMenuItem;
    private readonly ToolStripMenuItem _alwaysOnTopMenuItem;
    private readonly ToolStripMenuItem _startWithWindowsMenuItem;
    private readonly ToolStripMenuItem _trayIconMenuItem;
    private readonly ToolStripMenuItem _healthBarsMenuItem;
    private readonly ToolStripMenuItem _lowestPercentMenuItem;
    private readonly List<ToolStripMenuItem> _pinnedProviderItems = [];
    private readonly ToolStripMenuItem _exitMenuItem;

    private readonly WidgetViewModel _viewModel;
    private readonly Action _showWindowAction;
    private readonly Action _showSettingsAction;
    private readonly Action _exitAction;
    private readonly Action<bool>? _startWithWindowsChanged;
    private readonly Func<bool>? _isNotificationsEnabled;
    private readonly QuotaNotificationEvaluator _notificationEvaluator;

    internal Action? SaveAlertSettings { get; set; }
    internal AppSettings? AlertSettings { get; set; }
    internal AppSettings? TraySettings { get; set; }
    internal Action? SaveTraySettings { get; set; }
    internal event Action<QuotaNotificationType, bool>? Activity;
    internal Action<AlertMute>? SetMute { get; set; }
    internal Action? ToggleGhost { get; set; }
    internal Func<bool>? GhostActive { get; set; }
    internal Func<bool>? CanToggleGhost { get; set; }
    private Icon? _currentDynamicIcon;
    private bool _disposed;

    public TrayManager(
        WidgetViewModel viewModel,
        Action showWindowAction,
        Action showSettingsAction,
        Action exitAction,
        Action<bool>? startWithWindowsChanged = null,
        Func<bool>? isNotificationsEnabled = null)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _showWindowAction = showWindowAction ?? throw new ArgumentNullException(nameof(showWindowAction));
        _showSettingsAction = showSettingsAction ?? throw new ArgumentNullException(nameof(showSettingsAction));
        _exitAction = exitAction ?? throw new ArgumentNullException(nameof(exitAction));
        _startWithWindowsChanged = startWithWindowsChanged;
        _isNotificationsEnabled = isNotificationsEnabled;
        _notificationEvaluator = new QuotaNotificationEvaluator();
        _notificationEvaluator.ActivityOccurred += (kind, muted) => Activity?.Invoke(kind, muted);

        _contextMenu = new ContextMenuStrip();

        var baseFont = _contextMenu.Font ?? SystemFonts.DefaultFont;
        _showMenuItem = new ToolStripMenuItem("Open AIQuotaBar", null, (s, e) => _showWindowAction())
        {
            Font = new Font(baseFont, FontStyle.Bold)
        };

        _statusMenuItem = new ToolStripMenuItem("Waiting for quota data")
        {
            Enabled = false
        };

        _refreshMenuItem = new ToolStripMenuItem("Refresh", null, (s, e) =>
        {
            if (_viewModel.RefreshCommand.CanExecute(null))
            {
                _viewModel.RefreshCommand.Execute(null);
            }
        });

        _settingsMenuItem = new ToolStripMenuItem("Settings...", null, (s, e) => _showSettingsAction());

        _windowModeMenuItem = new ToolStripMenuItem("Window mode");
        _floatingModeMenuItem = new ToolStripMenuItem("Floating", null, (s, e) => _viewModel.DockMode = WidgetDockMode.Floating)
        {
            Checked = _viewModel.DockMode == WidgetDockMode.Floating
        };
        _dockTopMenuItem = new ToolStripMenuItem("Dock to top", null, (s, e) => _viewModel.DockMode = WidgetDockMode.Top)
        {
            Checked = _viewModel.DockMode == WidgetDockMode.Top
        };
        _dockBottomMenuItem = new ToolStripMenuItem("Dock to bottom", null, (s, e) => _viewModel.DockMode = WidgetDockMode.Bottom)
        {
            Checked = _viewModel.DockMode == WidgetDockMode.Bottom
        };

        _windowModeMenuItem.DropDownItems.Add(_floatingModeMenuItem);
        _windowModeMenuItem.DropDownItems.Add(_dockTopMenuItem);
        _windowModeMenuItem.DropDownItems.Add(_dockBottomMenuItem);

        _compactModeMenuItem = new ToolStripMenuItem("Compact Mode", null, (s, e) =>
        {
            _viewModel.IsCompactMode = !_viewModel.IsCompactMode;
        })
        {
            Checked = _viewModel.IsCompactMode,
            CheckOnClick = true,
            Enabled = _viewModel.IsFloatingMode
        };

        _alwaysOnTopMenuItem = new ToolStripMenuItem("Always on top", null, (s, e) =>
        {
            _viewModel.IsAlwaysOnTop = !_viewModel.IsAlwaysOnTop;
        })
        {
            Checked = _viewModel.IsAlwaysOnTop,
            CheckOnClick = true
        };

        _startWithWindowsMenuItem = new ToolStripMenuItem("Start with Windows", null, async (s, e) =>
        {
            if (s is ToolStripMenuItem item)
            {
                var isChecked = item.Checked;
                var success = await StartupManager.SetStartupAsync(isChecked);
                if (!success)
                {
                    item.Checked = !isChecked;
                }
                else
                {
                    _startWithWindowsChanged?.Invoke(isChecked);
                }
            }
        })
        {
            Checked = StartupManager.IsStartupEnabled(),
            CheckOnClick = true
        };

        _trayIconMenuItem = new ToolStripMenuItem("Tray icon");
        _healthBarsMenuItem = new ToolStripMenuItem("Health bars", null, (s, e) => ApplyTrayIconStyle(TrayIconStyle.HealthBars));
        _lowestPercentMenuItem = new ToolStripMenuItem("Lowest remaining %", null, (s, e) => ApplyTrayIconStyle(TrayIconStyle.LowestPercent));
        _trayIconMenuItem.DropDownItems.Add(_healthBarsMenuItem);
        _trayIconMenuItem.DropDownItems.Add(_lowestPercentMenuItem);

        _exitMenuItem = new ToolStripMenuItem("Exit", null, (s, e) => _exitAction());

        _contextMenu.Items.Add(_showMenuItem);
        _contextMenu.Items.Add(_statusMenuItem);
        _contextMenu.Items.Add(_refreshMenuItem);
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add("Open Quota overview...", null, (_, _) => _viewModel.OpenWorkspaceRequested?.Invoke(null));
        var muteMenu = new ToolStripMenuItem("Mute alerts");
        foreach (var (text, value) in new[] { ("1 hour", AlertMute.OneHour), ("2 hours", AlertMute.TwoHours),
            ("Until next restart", AlertMute.UntilRestart), ("Resume alerts", AlertMute.Resume) })
            muteMenu.DropDownItems.Add(text, null, (_, _) => SetMute?.Invoke(value));
        _contextMenu.Items.Add(muteMenu);
        var ghost = new ToolStripMenuItem("Click-through ghost mode", null, (_, _) => ToggleGhost?.Invoke());
        _contextMenu.Items.Add(ghost);
        _contextMenu.Items.Add(_settingsMenuItem);
        _contextMenu.Items.Add(AIQuotaBar.App.Platform.SupportLink.MenuTitle, null, (_, _) => AIQuotaBar.App.Platform.SupportLink.Open());
        _contextMenu.Items.Add(_trayIconMenuItem);
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add(_windowModeMenuItem);
        _contextMenu.Items.Add(_compactModeMenuItem);
        _contextMenu.Items.Add(_alwaysOnTopMenuItem);
        _contextMenu.Items.Add(_startWithWindowsMenuItem);
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add(_exitMenuItem);

        _contextMenu.Opening += async (s, e) =>
        {
            muteMenu.Text = AlertSettings?.AlertsMuted(DateTimeOffset.UtcNow) == true ? "Alerts muted" : "Mute alerts";
            ghost.Checked = GhostActive?.Invoke() == true;
            ghost.ToolTipText = ghost.Checked ? "Ghost mode active - select here to interact" : "Let mouse clicks pass through the floating widget";
            ghost.Enabled = CanToggleGhost?.Invoke() == true;
            var isEnabled = await StartupManager.IsStartupEnabledAsync();
            _startWithWindowsMenuItem.Checked = isEnabled;
            SyncTrayIconMenu();
        };

        var initialState = TrayHealthCalculator.Calculate(_viewModel.Providers);
        _currentDynamicIcon = TrayIconFactory.CreateIcon(initialState.HealthLevel);
        _statusMenuItem.Text = initialState.StatusMenuText;

        _notifyIcon = new NotifyIcon
        {
            Text = BuildTooltip(_viewModel.Providers),
            Icon = _currentDynamicIcon,
            ContextMenuStrip = _contextMenu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (s, e) => _showWindowAction();
        _notifyIcon.MouseClick += (s, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                _showWindowAction();
            }
        };
        _notifyIcon.BalloonTipClicked += (s, e) => _showWindowAction();

        // Subscribe to ViewModel property changes to keep tray checkmarks synchronized
        _viewModel.CompactModeChanged += OnCompactModeChanged;
        _viewModel.AlwaysOnTopChanged += OnAlwaysOnTopChanged;
        _viewModel.DockModeChanged += OnDockModeChanged;

        // Event-driven tray updates
        _viewModel.QuotaStateUpdated += OnQuotaStateUpdated;
        _viewModel.VisibilityStateUpdated += OnVisibilityStateUpdated;
        _viewModel.ProviderDiscoveryUpdated += OnProviderDiscoveryUpdated;
    }

    private void OnDockModeChanged(WidgetDockMode mode)
    {
        _floatingModeMenuItem.Checked = mode == WidgetDockMode.Floating;
        _dockTopMenuItem.Checked = mode == WidgetDockMode.Top;
        _dockBottomMenuItem.Checked = mode == WidgetDockMode.Bottom;
        _compactModeMenuItem.Enabled = mode == WidgetDockMode.Floating;
    }

    private void OnCompactModeChanged(bool isCompact)
    {
        _compactModeMenuItem.Checked = isCompact;
    }

    private void OnAlwaysOnTopChanged(bool isTopmost)
    {
        _alwaysOnTopMenuItem.Checked = isTopmost;
    }

    private void OnQuotaStateUpdated()
    {
        if (_disposed)
        {
            return;
        }

        UpdateTrayState(evaluateNotifications: true);
    }

    private void OnVisibilityStateUpdated()
    {
        if (_disposed)
        {
            return;
        }

        UpdateTrayState(evaluateNotifications: false);
    }

    private void OnProviderDiscoveryUpdated()
    {
        if (_disposed)
        {
            return;
        }

        UpdateTrayState(evaluateNotifications: false);
    }

    private void UpdateTrayState(bool evaluateNotifications)
    {
        var state = TrayHealthCalculator.Calculate(_viewModel.Providers);

        // 1. Update tooltip safely
        _notifyIcon.Text = BuildTooltip(_viewModel.Providers);

        // 2. Update context menu status line
        _statusMenuItem.Text = state.StatusMenuText;

        // 3. Update dynamic icon with leak-free management
        var numericWindow = SelectNumericWindow(_viewModel.Providers, TraySettings?.TrayIconStyle ?? TrayIconStyle.HealthBars, TraySettings?.PinnedTrayProviderId);
        var newIcon = numericWindow is { } selected
            ? TrayIconFactory.CreateNumericIcon(selected.Window.DisplayRemainingPercent, selected.Window.HealthLevel)
            : TrayIconFactory.CreateIcon(state.HealthLevel);
        var oldIcon = _currentDynamicIcon;

        _notifyIcon.Icon = newIcon;
        _currentDynamicIcon = newIcon;

        oldIcon?.Dispose();

        // 4. Extract visible quota observations
        var visibleObservations = _viewModel.Providers
            .Where(p => p.IsVisibleByPreference)
            .SelectMany(p => p.VisibleWindows.Select(w => new QuotaObservation(
                p.ProviderId,
                p.ProviderName,
                w.Id,
                w.RawDisplayName,
                w.RemainingPercent,
                w.Status,
                p.IsQuotaStale || !p.IsProviderDetected, w.ResetsAt, p.LastSnapshot?.Timestamp, p.LastSnapshot?.AccountScope, w.Pace)))
            .ToList();

        var isEnabled = _isNotificationsEnabled?.Invoke() ?? true;

        var pro = _viewModel.IsPro;
        var now = DateTimeOffset.UtcNow;
        var readings = _viewModel.Providers
            .Where(p => p.IsVisibleByPreference && p.IsProviderDetected && p.LastSnapshot != null)
            .Select(p => new QuotaReading(p.LastSnapshot!, p.IsQuotaStale)).ToArray();
        var notification = _notificationEvaluator.Evaluate(visibleObservations, isEnabled,
            pro ? AlertSettings?.LowQuotaThresholdPercent ?? 10 : 10,
            pro && AlertSettings?.RecoveryNotificationsEnabled == true,
            pro && AlertSettings?.SurplusReminderEnabled == true, silent: !evaluateNotifications,
            providerThreshold: id => AlertSettings?.EffectiveThreshold(id, pro) ?? 10,
            predictive: pro && AlertSettings?.PredictiveAlertsEnabled == true,
            muted: AlertSettings?.AlertsMuted(now) == true,
            surplusEligible: obs =>
            {
                var reading = readings.FirstOrDefault(r => r.Snapshot.ProviderId == obs.ProviderId);
                var window = reading?.Snapshot.Windows.FirstOrDefault(w => w.Id == obs.WindowId);
                return window != null && QuotaAdvisor.IsSurplus(new(obs.ProviderId, obs.ProviderDisplayName, window),
                    readings, now, TimeSpan.FromHours(1), 10, id => AlertSettings?.EffectiveThreshold(id, pro) ?? 10);
            });
        if (notification == null && pro && evaluateNotifications && AlertSettings is { } settings)
        {
            var fresh = _viewModel.Providers.Where(p => p.IsVisibleByPreference && p.IsProviderDetected && !p.IsQuotaStale)
                .Select(p => p.LastSnapshot).OfType<Core.Models.ProviderSnapshot>();
            notification = _notificationEvaluator.ExpiringCredit(fresh, DateTimeOffset.UtcNow, settings);
            if (notification != null) SaveAlertSettings?.Invoke();
        }
        if (notification != null)
            _notifyIcon.ShowBalloonTip(3000, notification.Title, notification.Message, notification.Icon);
    }


    internal void RefreshTraySettings()
    {
        SyncTrayIconMenu();
        if (!_disposed) UpdateTrayState(evaluateNotifications: false);
    }

    private void ApplyTrayIconStyle(TrayIconStyle style, string? providerId = null)
    {
        if (TraySettings == null) return;
        TraySettings.TrayIconStyle = style;
        TraySettings.PinnedTrayProviderId = style == TrayIconStyle.PinnedProviderPercent ? providerId : null;
        SaveTraySettings?.Invoke();
        RefreshTraySettings();
    }

    private void SyncTrayIconMenu()
    {
        var settings = TraySettings;
        _healthBarsMenuItem.Checked = settings?.TrayIconStyle == TrayIconStyle.HealthBars;
        _lowestPercentMenuItem.Checked = settings?.TrayIconStyle == TrayIconStyle.LowestPercent;
        foreach (var item in _pinnedProviderItems)
        {
            _trayIconMenuItem.DropDownItems.Remove(item);
            item.Dispose();
        }
        _pinnedProviderItems.Clear();

        foreach (var provider in _viewModel.Providers
            .Where(provider => provider.IsProviderDetected)
            .OrderBy(provider => provider.ProviderName, StringComparer.CurrentCultureIgnoreCase))
        {
            var providerId = provider.ProviderId;
            var item = new ToolStripMenuItem($"Pin: {provider.ShortDisplayName}", null,
                (_, _) => ApplyTrayIconStyle(TrayIconStyle.PinnedProviderPercent, providerId))
            {
                Checked = settings?.TrayIconStyle == TrayIconStyle.PinnedProviderPercent &&
                    string.Equals(settings.PinnedTrayProviderId, providerId, StringComparison.OrdinalIgnoreCase)
            };
            _pinnedProviderItems.Add(item);
            _trayIconMenuItem.DropDownItems.Add(item);
        }
    }

    private static IEnumerable<(ProviderSectionViewModel Provider, QuotaWindowViewModel Window)> TightestWindows(
        IEnumerable<ProviderSectionViewModel> providers)
    {
        foreach (var provider in providers.Where(p => p.IsProviderDetected && p.IsVisibleByPreference && p.IsAvailable && !p.IsQuotaStale))
        {
            var tightest = provider.VisibleWindows.Where(w => w.HasKnownQuota).MinBy(w => w.RemainingPercent);
            if (tightest != null) yield return (provider, tightest);
        }
    }

    internal static string BuildTooltip(IEnumerable<ProviderSectionViewModel> providers)
    {
        var lines = new List<string> { "AIQuotaBar" };
        var now = DateTimeOffset.Now;
        foreach (var (provider, window) in TightestWindows(providers))
        {
            var countdown = window.ResetsAt is { } reset && reset > now
                ? CountdownFormatter.FormatDuration(reset - now) : window.ResetCountdown;
            var detail = string.IsNullOrEmpty(countdown) ? "" : $" ({countdown})";
            lines.Add($"{provider.ShortDisplayName}: {window.DisplayRemainingPercent}%{detail}");
        }
        if (lines.Count == 1)
        {
            var state = TrayHealthCalculator.Calculate(providers);
            return state.HasVisibleQuotaData ? "AIQuotaBar - Waiting for current quota" : state.TooltipText;
        }
        return TrayHealthCalculator.SafeTruncate(string.Join(Environment.NewLine, lines), 127);
    }

    internal static (ProviderSectionViewModel Provider, QuotaWindowViewModel Window)? SelectNumericWindow(
        IEnumerable<ProviderSectionViewModel> providers, TrayIconStyle style, string? pinnedProviderId)
    {
        if (style == TrayIconStyle.HealthBars) return null;
        var candidates = TightestWindows(providers).OrderBy(row => row.Window.RemainingPercent).ToArray();
        if (style == TrayIconStyle.PinnedProviderPercent)
        {
            foreach (var row in candidates)
                if (string.Equals(row.Provider.ProviderId, pinnedProviderId, StringComparison.OrdinalIgnoreCase)) return row;
        }
        return candidates.Length == 0 ? null : candidates[0];
    }

    internal void TestAlert() => _notifyIcon.ShowBalloonTip(3000, "AIQuotaBar - Test alert",
        "Windows notifications are available for AIQuotaBar.", ToolTipIcon.Info);

    public void UpdateStartWithWindowsChecked(bool enabled)
    {
        _startWithWindowsMenuItem.Checked = enabled;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        _viewModel.CompactModeChanged -= OnCompactModeChanged;
        _viewModel.AlwaysOnTopChanged -= OnAlwaysOnTopChanged;
        _viewModel.DockModeChanged -= OnDockModeChanged;
        _viewModel.QuotaStateUpdated -= OnQuotaStateUpdated;
        _viewModel.VisibilityStateUpdated -= OnVisibilityStateUpdated;
        _viewModel.ProviderDiscoveryUpdated -= OnProviderDiscoveryUpdated;

        _notifyIcon.Visible = false;
        _notifyIcon.Icon = null;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();

        _currentDynamicIcon?.Dispose();
        _currentDynamicIcon = null;
    }
}
