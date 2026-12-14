namespace AIQuotaBar.App.ViewModels;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using AIQuotaBar.App.Layout;
using AIQuotaBar.App.Providers;
using AIQuotaBar.App.Settings;

public sealed class SettingsViewModel : ViewModelBase, IDisposable
{
    private readonly AppSettings _settings;
    private readonly SettingsManager _settingsManager;
    private readonly WidgetViewModel? _widgetViewModel;
    private readonly Action<Uri>? _urlLauncher;
    private bool _lowQuotaNotificationsEnabled;
    private bool _isRescanning;
    private string _rescanStatusText = "Run a scan to check provider availability.";
    private bool _disposed;

    public IReadOnlyList<Themes.AppThemeMode> ThemesAvailable { get; } = Enum.GetValues<Themes.AppThemeMode>();
    public Themes.AppThemeMode Theme
    {
        get => _settings.Theme;
        set { if (_settings.Theme != value) { _settings.Theme = value; ApplyDesktopSettings(); } }
    }
    public IReadOnlyList<WidgetTextScale> TextScales { get; } = Enum.GetValues<WidgetTextScale>();
    public WidgetTextScale TextScale
    {
        get => _settings.WidgetTextScale;
        set { if (_settings.WidgetTextScale != value) { _settings.WidgetTextScale = value; ApplyDesktopSettings(); } }
    }
    public IReadOnlyList<TrayChoice> TrayChoices
    {
        get
        {
            var choices = new List<TrayChoice> { new("Health bars", TrayIconStyle.HealthBars, null),
                new("Lowest remaining %", TrayIconStyle.LowestPercent, null) };
            if (_widgetViewModel != null)
                choices.AddRange(_widgetViewModel.Providers.Where(p => p.IsProviderDetected ||
                    (_settings.TrayIconStyle == TrayIconStyle.PinnedProviderPercent && p.ProviderId == _settings.PinnedTrayProviderId))
                    .Select(p => new TrayChoice($"Pin: {p.ShortDisplayName}", TrayIconStyle.PinnedProviderPercent, p.ProviderId)));
            return choices;
        }
    }
    public TrayChoice? SelectedTray
    {
        get => TrayChoices.FirstOrDefault(c => c.Style == _settings.TrayIconStyle &&
            (c.Style != TrayIconStyle.PinnedProviderPercent || c.ProviderId == _settings.PinnedTrayProviderId));
        set
        {
            if (value == null || value == SelectedTray) return;
            _settings.TrayIconStyle = value.Style;
            _settings.PinnedTrayProviderId = value.ProviderId;
            ApplyDesktopSettings();
        }
    }
    internal void RefreshTrayChoices()
    {
        OnPropertyChanged(nameof(TrayChoices));
        OnPropertyChanged(nameof(SelectedTray));
    }

    public bool HotkeyEnabled
    {
        get => _settings.GlobalHotkeyEnabled;
        set { if (_settings.GlobalHotkeyEnabled != value) { _settings.GlobalHotkeyEnabled = value; ApplyDesktopSettings(); } }
    }
    public IReadOnlyDictionary<Platform.HotkeyPreset, string> Shortcuts { get; } = new Dictionary<Platform.HotkeyPreset, string>
    {
        [Platform.HotkeyPreset.CtrlAltQ] = "Ctrl+Alt+Q", [Platform.HotkeyPreset.CtrlShiftQ] = "Ctrl+Shift+Q",
        [Platform.HotkeyPreset.CtrlAltA] = "Ctrl+Alt+A", [Platform.HotkeyPreset.WinAltQ] = "Win+Alt+Q"
    };
    public Platform.HotkeyPreset Shortcut
    {
        get => _settings.GlobalHotkeyPreset;
        set { if (_settings.GlobalHotkeyPreset != value) { _settings.GlobalHotkeyPreset = value; ApplyDesktopSettings(); } }
    }
    internal Action? NotificationSettingsChanged { get; set; }
    internal Func<string>? DesktopSettingsChanged { get; set; }
    public string HotkeyStatus { get; internal set; } = "Shortcut off.";
    public string EffectiveThresholdSummary
    {
        get
        {
            bool pro = _widgetViewModel?.IsPro == true;
            int overrides = pro ? _settings.ProviderLowQuotaThresholds.Count : 0;
            return $"Notify when visible quota drops below {(pro ? _settings.LowQuotaThresholdPercent : 10)}%." +
                (overrides > 0 ? $" Custom thresholds for {overrides} provider(s)." : "");
        }
    }
    internal void UpdateAlertOptions()
    {
        _lowQuotaNotificationsEnabled = _settings.LowQuotaNotificationsEnabled;
        OnPropertyChanged(nameof(LowQuotaNotificationsEnabled));
        OnPropertyChanged(nameof(EffectiveThresholdSummary));
    }
    private void ApplyDesktopSettings()
    {
        _settingsManager.Save(_settings);
        HotkeyStatus = DesktopSettingsChanged?.Invoke() ?? HotkeyStatus;
        OnPropertyChanged(nameof(HotkeyStatus));
    }

    public Action? RequestClose { get; set; }

    public ObservableCollection<ProviderSetupItemViewModel> ProviderSetupItems { get; } = new();
    public ObservableCollection<ProviderVisibilityItemViewModel> Providers { get; } = new();

    public bool IsRescanning
    {
        get => _isRescanning;
        private set
        {
            if (SetProperty(ref _isRescanning, value))
            {
                OnPropertyChanged(nameof(CanRescan));
                OnPropertyChanged(nameof(RescanButtonText));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public sealed record TrayChoice(string Label, TrayIconStyle Style, string? ProviderId);

    public bool CanRescan => !IsRescanning && (_widgetViewModel == null || !_widgetViewModel.IsDiscoveringProviders);

    public string RescanStatusText
    {
        get => _rescanStatusText;
        private set => SetProperty(ref _rescanStatusText, value);
    }

    public string RescanButtonText => IsRescanning ? "Testing providers..." : "Test All Providers";

    public WidgetDockMode DockMode
    {
        get => _settings.DockMode;
        set
        {
            if (_settings.DockMode != value)
            {
                _settings.DockMode = value;
                _settingsManager.Save(_settings);
                if (_widgetViewModel != null && _widgetViewModel.DockMode != value)
                {
                    _widgetViewModel.DockMode = value;
                }
                OnPropertyChanged(nameof(DockMode));
                OnPropertyChanged(nameof(IsFloatingDockMode));
                OnPropertyChanged(nameof(IsTopDockMode));
                OnPropertyChanged(nameof(IsBottomDockMode));
            }
        }
    }

    public bool IsFloatingDockMode
    {
        get => DockMode == WidgetDockMode.Floating;
        set
        {
            if (value)
            {
                DockMode = WidgetDockMode.Floating;
            }
        }
    }

    public bool IsTopDockMode
    {
        get => DockMode == WidgetDockMode.Top;
        set
        {
            if (value)
            {
                DockMode = WidgetDockMode.Top;
            }
        }
    }

    public bool IsBottomDockMode
    {
        get => DockMode == WidgetDockMode.Bottom;
        set
        {
            if (value)
            {
                DockMode = WidgetDockMode.Bottom;
            }
        }
    }

    private bool _autoHideDockedBar;

    public bool AutoHideDockedBar
    {
        get => _autoHideDockedBar;
        set
        {
            if (SetProperty(ref _autoHideDockedBar, value))
            {
                _settings.AutoHideDockedBar = value;
                _settingsManager.Save(_settings);
                if (_widgetViewModel != null)
                {
                    _widgetViewModel.AutoHideDockedBar = value;
                }
            }
        }
    }

    public bool LowQuotaNotificationsEnabled
    {
        get => _lowQuotaNotificationsEnabled;
        set
        {
            if (SetProperty(ref _lowQuotaNotificationsEnabled, value))
            {
                _settings.LowQuotaNotificationsEnabled = value;
                _settingsManager.Save(_settings);
                NotificationSettingsChanged?.Invoke();
            }
        }
    }

    public string AppVersionText
    {
        get
        {
            var version = typeof(SettingsViewModel).Assembly.GetName().Version;
            if (version != null)
            {
                return $"AIQuotaBar {version.Major}.{version.Minor}.{version.Build}";
            }
            return "AIQuotaBar";
        }
    }

    public bool IsAlwaysOnTop
    {
        get => _widgetViewModel?.IsAlwaysOnTop ?? _settings.IsAlwaysOnTop;
        set
        {
            _settings.IsAlwaysOnTop = value;
            if (_widgetViewModel != null) _widgetViewModel.IsAlwaysOnTop = value;
            _settingsManager.Save(_settings);
            OnPropertyChanged(nameof(IsAlwaysOnTop));
        }
    }

    private void OnPinChanged(bool value) => OnPropertyChanged(nameof(IsAlwaysOnTop));
    private void OnAutoHideChanged(bool value) => SetProperty(ref _autoHideDockedBar, value, nameof(AutoHideDockedBar));

    internal string Diagnostics(bool packaged)
    {
        var lines = new List<string>
        {
            AppVersionText, $"Packaging: {(packaged ? "Microsoft Store" : "Portable")}",
            $"OS version: {Environment.OSVersion.Version}", $"Theme: {_settings.Theme}", $"Dock mode: {DockMode}",
            $"Tray icon style: {_settings.TrayIconStyle}", $"Text scale: {TextScale}",
            "ProviderId | DiscoveryStatus | LastQuotaStatus | LatencyMs | WindowCount"
        };
        foreach (var provider in ProviderCatalog.All)
        {
            var section = _widgetViewModel?.Providers.FirstOrDefault(p => p.ProviderId == provider.Id);
            bool polled = section?.LastRefreshedAt != null;
            lines.Add($"{provider.Id} | {section?.DiscoveryStatus.ToString() ?? "Unknown"} | " +
                $"{(polled ? section!.Status.ToString() : "Unknown")} | " +
                $"{(polled ? section!.LastRefreshLatencyMilliseconds?.ToString() : null) ?? "-"} | " +
                $"{(polled ? section!.LastSnapshot?.Windows.Count.ToString() : null) ?? "-"}");
        }
        return string.Join(Environment.NewLine, lines);
    }

    internal Action? SettingsImported { get; set; }
    internal byte[] ExportSettings() => SettingsBackupService.Export(_settings);
    internal void ImportSettings(System.IO.Stream stream)
    {
        var candidate = SettingsBackupService.Read(stream, _settings);
        _settingsManager.SaveChecked(candidate);
        SettingsBackupService.Apply(candidate, _settings);
        if (_widgetViewModel != null)
        {
            _widgetViewModel.IsCompactMode = candidate.IsCompactMode;
            _widgetViewModel.IsAlwaysOnTop = candidate.IsAlwaysOnTop;
            _widgetViewModel.AutoHideDockedBar = candidate.AutoHideDockedBar;
            _widgetViewModel.DockMode = candidate.DockMode;
            _widgetViewModel.DockedHorizontalAnchor = candidate.DockedHorizontalAnchor;
            _widgetViewModel.UpdateVisibility(_settings);
            _widgetViewModel.ApplyPowerSettings(_widgetViewModel.IsPro);
        }
        _settings.WidgetWidth = candidate.WidgetWidth;
        _autoHideDockedBar = candidate.AutoHideDockedBar;
        UpdateAlertOptions();
        PopulateProviders();
        HotkeyStatus = DesktopSettingsChanged?.Invoke() ?? HotkeyStatus;
        SettingsImported?.Invoke();
        OnPropertyChanged(string.Empty);
    }

    internal void MoveProvider(ProviderVisibilityItemViewModel item, int offset)
    {
        int index = Providers.IndexOf(item);
        int target = index + offset;
        if (index < 0 || target < 0 || target >= Providers.Count) return;
        Providers.Move(index, target);
        _settings.ProviderOrder = Providers.Select(p => p.ProviderId).ToList();
        _settingsManager.Save(_settings);
        _widgetViewModel?.UpdateVisibility(_settings);
    }

    public string PublisherText => "Publisher: AGIFutures";

    public ICommand ResetDefaultsCommand { get; }
    public ICommand RescanCommand { get; }
    public ICommand CloseCommand { get; }
    public ICommand OpenGitHubCommand { get; }
    public ICommand OpenPrivacyCommand { get; }

    public SettingsViewModel(
        AppSettings settings,
        SettingsManager settingsManager,
        WidgetViewModel? widgetViewModel = null,
        Action<Uri>? urlLauncher = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _settingsManager = settingsManager ?? throw new ArgumentNullException(nameof(settingsManager));
        _widgetViewModel = widgetViewModel;
        _urlLauncher = urlLauncher;
        _lowQuotaNotificationsEnabled = _settings.LowQuotaNotificationsEnabled;
        _autoHideDockedBar = _settings.AutoHideDockedBar;

        if (_widgetViewModel != null)
        {
            _widgetViewModel.PropertyChanged += OnWidgetPropertyChanged;
            _widgetViewModel.ProviderCheckChanged += UpdateCheckBanner;
            if (_widgetViewModel.ProviderCheck is { } check) UpdateCheckBanner(check.Running, check.Message);
            _widgetViewModel.AutoHideDockedBarChanged += OnAutoHideChanged;
            _widgetViewModel.AlwaysOnTopChanged += OnPinChanged;
            _widgetViewModel.VisibilityStateUpdated += SynchroniseWindows;
            _widgetViewModel.DockModeChanged += OnWidgetDockModeChanged;
            _widgetViewModel.ProviderDiscoveryUpdated += OnProviderDiscoveryUpdated;
            _widgetViewModel.QuotaStateUpdated += OnQuotaStateUpdated;
            foreach (var provider in _widgetViewModel.Providers)
            {
                provider.PropertyChanged += OnProviderSectionPropertyChanged;
            }
        }

        ResetDefaultsCommand = new RelayCommand(ResetDefaults);
        RescanCommand = new RelayCommand(async () => await RescanProvidersAsync(), () => CanRescan);
        CloseCommand = new RelayCommand(() => RequestClose?.Invoke());
        OpenGitHubCommand = new RelayCommand(() => OpenUrl("https://github.com/MDoots/AIQuotaBar"));
        OpenPrivacyCommand = new RelayCommand(() => OpenUrl("https://github.com/MDoots/AIQuotaBar/blob/main/PRIVACY.md"));

        PopulateSetupItems();
        PopulateProviders();
        UpdateProviderSetupStatus();
    }

    private void OpenUrl(string url)
    {
        try
        {
            var uri = new Uri(url);
            if (_urlLauncher != null)
            {
                _urlLauncher(uri);
            }
            else
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = uri.AbsoluteUri,
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // Ignored
        }
    }

    private void OnWidgetDockModeChanged(WidgetDockMode mode)
    {
        _settings.DockMode = mode;
        OnPropertyChanged(nameof(DockMode));
        OnPropertyChanged(nameof(IsFloatingDockMode));
        OnPropertyChanged(nameof(IsTopDockMode));
        OnPropertyChanged(nameof(IsBottomDockMode));
    }

    private void OnWidgetPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(WidgetViewModel.IsDiscoveringProviders)) return;
        OnPropertyChanged(nameof(CanRescan));
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnProviderDiscoveryUpdated()
    {
        SynchroniseWindows();
        UpdateProviderSetupStatus();
        RefreshTrayChoices();
        OnPropertyChanged(nameof(CanRescan));
    }

    private void OnQuotaStateUpdated()
    {
        SynchroniseWindows();
        UpdateProviderSetupStatus();
    }

    private void OnProviderSectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProviderSectionViewModel.Status)
            or nameof(ProviderSectionViewModel.StatusMessage)
            or nameof(ProviderSectionViewModel.IsLoading)
            or nameof(ProviderSectionViewModel.HasWindows)
            or nameof(ProviderSectionViewModel.DiscoveryStatus)
            or nameof(ProviderSectionViewModel.LastPollText))
        {
            UpdateProviderSetupStatus();
        }
    }

    public async Task RescanProvidersAsync()
    {
        if (IsRescanning || (_widgetViewModel != null && _widgetViewModel.IsDiscoveringProviders))
        {
            return;
        }

        ReportCheck(true, "Testing providers...");
        var minimumDisplay = Task.Delay(350);
        try
        {
            if (_widgetViewModel != null)
            {
                await _widgetViewModel.TestAllProvidersAsync();
            }

            await minimumDisplay;
            ReportCheck(false, BuildRescanSummary());
        }
        catch (OperationCanceledException)
        {
            await minimumDisplay;
            ReportCheck(false, $"Check cancelled at {DateTime.Now:HH:mm:ss}. Try again.");
        }
        catch
        {
            await minimumDisplay;
            ReportCheck(false, $"Check failed at {DateTime.Now:HH:mm:ss}. Unable to check provider installations.");
        }
        finally
        {
            UpdateProviderSetupStatus();
        }
    }

    private void ReportCheck(bool running, string message)
    {
        if (_widgetViewModel != null) _widgetViewModel.ReportProviderCheck(running, message);
        else UpdateCheckBanner(running, message);
    }

    private void UpdateCheckBanner(bool running, string message)
    {
        IsRescanning = running;
        RescanStatusText = message;
    }

    private string BuildRescanSummary()
    {
        IEnumerable<ProviderSectionViewModel> sections = (IEnumerable<ProviderSectionViewModel>?)_widgetViewModel?.Providers
            ?? Array.Empty<ProviderSectionViewModel>();
        var total = sections.Count();
        var missing = sections.Count(s => s.DiscoveryStatus == ProviderDiscoveryStatus.NotDetected);
        var connected = sections.Count(s => s.DiscoveryStatus == ProviderDiscoveryStatus.Detected &&
            s.LastRefreshedAt.HasValue && !s.IsQuotaStale && s.Status == Core.Models.ProviderStatus.Available);
        var attention = total - missing - connected;
        var outcomes = new List<string>();
        if (connected > 0) outcomes.Add($"{connected} connected");
        if (missing > 0) outcomes.Add($"{missing} not installed");
        if (attention > 0) outcomes.Add($"{attention} need{(attention == 1 ? "s" : "")} attention");
        if (outcomes.Count == 0) outcomes.Add("no provider results");
        return $"Checked {total} provider{(total == 1 ? "" : "s")} at {DateTime.Now:HH:mm:ss} - {string.Join(", ", outcomes)}";
    }

    public void UpdateProviderSetupStatus()
    {
        foreach (var item in ProviderSetupItems)
        {
            var section = _widgetViewModel?.Providers.FirstOrDefault(p => string.Equals(p.ProviderId, item.ProviderId, StringComparison.OrdinalIgnoreCase));
            var discoveryStatus = section?.DiscoveryStatus ?? ProviderDiscoveryStatus.Unknown;
            if (_widgetViewModel?.IsDiscoveringProviders == true && discoveryStatus == ProviderDiscoveryStatus.Unknown)
            {
                discoveryStatus = ProviderDiscoveryStatus.Checking;
            }
            item.UpdateStatus(discoveryStatus, section);
        }
    }

    private void PopulateSetupItems()
    {
        ProviderSetupItems.Clear();
        var descriptors = _widgetViewModel?.Descriptors ?? ProviderCatalog.All;
        if (descriptors.Count == 0)
        {
            descriptors = ProviderCatalog.All;
        }

        foreach (var descriptor in descriptors)
        {
            var setupItem = new ProviderSetupItemViewModel(
                descriptor,
                _urlLauncher,
                () => _widgetViewModel?.RefreshProviderAsync(descriptor.Id) ?? Task.CompletedTask,
                ClearProviderExecutableOverride,
                _settings.ProviderExecutableOverrides?.ContainsKey(descriptor.Id) == true);
            ProviderSetupItems.Add(setupItem);
        }
    }

    public bool SetProviderExecutableOverride(string providerId, string path)
    {
        if (ProviderCatalog.GetDescriptor(providerId) == null ||
            !ProviderExecutablePathResolver.TryNormalizeLocalPath(path, out var normalizedPath))
            return false;

        // Discovery reads this preference off-thread. Publish the whole dictionary at once.
        _settings.ProviderExecutableOverrides = new Dictionary<string, string>(_settings.ProviderExecutableOverrides ?? [], StringComparer.OrdinalIgnoreCase)
        {
            [providerId] = normalizedPath
        };
        _settingsManager.Save(_settings);
        ProviderSetupItems.FirstOrDefault(item => item.ProviderId == providerId)?.SetCustomExecutablePath(true);
        _ = _widgetViewModel?.RefreshProviderAsync(providerId, changedPath: true);
        return true;
    }

    private void ClearProviderExecutableOverride(string providerId)
    {
        var next = new Dictionary<string, string>(_settings.ProviderExecutableOverrides ?? [], StringComparer.OrdinalIgnoreCase);
        next.Remove(providerId);
        _settings.ProviderExecutableOverrides = next;
        _settingsManager.Save(_settings);
        ProviderSetupItems.FirstOrDefault(item => item.ProviderId == providerId)?.SetCustomExecutablePath(false);
        _ = _widgetViewModel?.RefreshProviderAsync(providerId, changedPath: true);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_widgetViewModel != null)
        {
            _widgetViewModel.PropertyChanged -= OnWidgetPropertyChanged;
            _widgetViewModel.ProviderCheckChanged -= UpdateCheckBanner;
            _widgetViewModel.AutoHideDockedBarChanged -= OnAutoHideChanged;
            _widgetViewModel.AlwaysOnTopChanged -= OnPinChanged;
            _widgetViewModel.VisibilityStateUpdated -= SynchroniseWindows;
            _widgetViewModel.DockModeChanged -= OnWidgetDockModeChanged;
            _widgetViewModel.ProviderDiscoveryUpdated -= OnProviderDiscoveryUpdated;
            _widgetViewModel.QuotaStateUpdated -= OnQuotaStateUpdated;
            foreach (var provider in _widgetViewModel.Providers)
            {
                provider.PropertyChanged -= OnProviderSectionPropertyChanged;
            }
        }
    }

    private void SynchroniseWindows()
    {
        if (_widgetViewModel == null) return;
        foreach (var item in Providers)
        {
            item.SetIsVisibleSilently(_settings.IsProviderVisible(item.ProviderId));
            var section = _widgetViewModel.Providers.FirstOrDefault(p => p.ProviderId == item.ProviderId);
            var windows = section?.AllWindows.Select(w => (w.Id, Name: w.RawDisplayName)).ToList() ?? [];
            if (windows.Count == 0 && section?.LastSnapshot?.Status != AIQuotaBar.Core.Models.ProviderStatus.Available && ProviderCatalog.GetDescriptor(item.ProviderId) is { } descriptor)
                windows.AddRange(descriptor.KnownQuotaWindows.Select(w => (w.Id, w.DisplayName)));
            if (!item.Windows.Select(w => (w.WindowId, w.DisplayName)).SequenceEqual(windows))
            {
                item.Windows.Clear();
                foreach (var w in windows)
                    item.Windows.Add(new(item.ProviderId, w.Id, w.Name,
                        _settings.IsQuotaWindowVisible(item.ProviderId, w.Id), OnWindowVisibilityChanged));
            }
            else foreach (var w in item.Windows)
                w.SetIsVisibleSilently(_settings.IsQuotaWindowVisible(item.ProviderId, w.WindowId));
        }
    }

    private void PopulateProviders()
    {
        Providers.Clear();

        if (_widgetViewModel != null && _widgetViewModel.Providers.Count > 0)
        {
            foreach (var providerSection in _widgetViewModel.Providers.OrderBy(p => _settings.OrderOf(p.ProviderId)))
            {
                var providerItem = new ProviderVisibilityItemViewModel(
                    providerSection.ProviderId,
                    providerSection.ProviderName,
                    _settings.IsProviderVisible(providerSection.ProviderId),
                    OnProviderVisibilityChanged);

                var allWindows = providerSection.AllWindows;
                if (allWindows.Count > 0)
                {
                    foreach (var window in allWindows)
                    {
                        var isWindowVisible = _settings.IsQuotaWindowVisible(providerSection.ProviderId, window.Id);
                        providerItem.Windows.Add(new QuotaWindowVisibilityItemViewModel(
                            providerSection.ProviderId,
                            window.Id,
                            window.RawDisplayName,
                            isWindowVisible,
                            OnWindowVisibilityChanged));
                    }
                }
                else if (providerSection.LastSnapshot?.Status != AIQuotaBar.Core.Models.ProviderStatus.Available)
                {
                    AddFallbackWindows(providerItem, providerSection.ProviderId);
                }

                Providers.Add(providerItem);
            }
        }
        else
        {
            // Fallback default provider configuration using ProviderCatalog
            foreach (var descriptor in ProviderCatalog.All.OrderBy(d => _settings.OrderOf(d.Id)))
            {
                var item = new ProviderVisibilityItemViewModel(
                    descriptor.Id,
                    descriptor.DisplayName,
                    _settings.IsProviderVisible(descriptor.Id),
                    OnProviderVisibilityChanged);
                AddFallbackWindows(item, descriptor.Id);
                Providers.Add(item);
            }
        }
    }

    private void AddFallbackWindows(ProviderVisibilityItemViewModel providerItem, string providerId)
    {
        var descriptor = ProviderCatalog.GetDescriptor(providerId);
        if (descriptor != null)
        {
            foreach (var known in descriptor.KnownQuotaWindows)
            {
                providerItem.Windows.Add(new QuotaWindowVisibilityItemViewModel(
                    descriptor.Id,
                    known.Id,
                    known.DisplayName,
                    _settings.IsQuotaWindowVisible(descriptor.Id, known.Id),
                    OnWindowVisibilityChanged));
            }
        }
    }

    private void OnProviderVisibilityChanged(string providerId, bool isVisible)
    {
        _settings.SetProviderVisible(providerId, isVisible);
        _settingsManager.Save(_settings);
        _widgetViewModel?.UpdateVisibility(_settings);
    }

    private void OnWindowVisibilityChanged(string providerId, string windowId, bool isVisible)
    {
        _settings.SetQuotaWindowVisible(providerId, windowId, isVisible);
        _settingsManager.Save(_settings);
        _widgetViewModel?.UpdateVisibility(_settings);
    }

    public void ResetDefaults()
    {
        _settings.ResetVisibilityDefaults();
        _settingsManager.Save(_settings);

        foreach (var provider in Providers)
        {
            provider.SetIsVisibleSilently(true);
            foreach (var window in provider.Windows)
            {
                window.SetIsVisibleSilently(true);
            }
        }

        _widgetViewModel?.UpdateVisibility(_settings);
    }
}

public sealed class ProviderVisibilityItemViewModel : ViewModelBase
{
    private readonly Action<string, bool> _onChanged;
    private bool _isVisible;

    public string ProviderId { get; }
    public string DisplayName { get; }
    public ObservableCollection<QuotaWindowVisibilityItemViewModel> Windows { get; } = new();

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (SetProperty(ref _isVisible, value))
            {
                _onChanged(ProviderId, value);
            }
        }
    }

    public ProviderVisibilityItemViewModel(
        string providerId,
        string displayName,
        bool isVisible,
        Action<string, bool> onChanged)
    {
        ProviderId = providerId ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
        _isVisible = isVisible;
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
    }

    public void SetIsVisibleSilently(bool isVisible)
    {
        _isVisible = isVisible;
        OnPropertyChanged(nameof(IsVisible));
    }
}

public sealed class QuotaWindowVisibilityItemViewModel : ViewModelBase
{
    private readonly Action<string, string, bool> _onChanged;
    private bool _isVisible;

    public string ProviderId { get; }
    public string WindowId { get; }
    public string DisplayName { get; }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (SetProperty(ref _isVisible, value))
            {
                _onChanged(ProviderId, WindowId, value);
            }
        }
    }

    public QuotaWindowVisibilityItemViewModel(
        string providerId,
        string windowId,
        string displayName,
        bool isVisible,
        Action<string, string, bool> onChanged)
    {
        ProviderId = providerId ?? string.Empty;
        WindowId = windowId ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
        _isVisible = isVisible;
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
    }

    public void SetIsVisibleSilently(bool isVisible)
    {
        _isVisible = isVisible;
        OnPropertyChanged(nameof(IsVisible));
    }
}
