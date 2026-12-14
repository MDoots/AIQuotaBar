namespace AIQuotaBar.App;

using System.IO;
using System.Windows;
using System.Windows.Interop;
using AIQuotaBar.App.Layout;
using AIQuotaBar.App.Services;
using AIQuotaBar.App.Settings;
using AIQuotaBar.App.Tray;
using AIQuotaBar.App.ViewModels;
using AIQuotaBar.App.Views;

public partial class App : Application
{
    private Themes.ThemeManager? _themeManager;
    private Platform.GlobalHotkeyManager? _hotkey;
    private bool _ghostActive;
    private Platform.SingleInstanceGuard? _instance;
    private SettingsManager? _settingsManager;
    private AppSettings? _settings;
    private WidgetViewModel? _viewModel;
    private WorkspaceViewModel? _workspaceModel;
    private WorkspaceWindow? _workspace;
    private WidgetWindow? _window;
    private TrayManager? _trayManager;
    private PowerResumeCoordinator? _powerResumeCoordinator;
    private WidgetDockMode _appliedDockMode = WidgetDockMode.Floating;

    internal static bool IsLocalReviewPreview { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        IsLocalReviewPreview = !Platform.PackageIdentity.IsPackaged && e.Args.Contains("--local-review-preview", StringComparer.Ordinal);
        var previewInstance = IsLocalReviewPreview
            ? "ReviewPreview." + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value
            : null;
        _instance = new Platform.SingleInstanceGuard(() => Dispatcher.BeginInvoke(ShowMainWindow), previewInstance);
        if (!_instance.IsPrimary)
        {
            Shutdown();
            return;
        }
        _settingsManager = new SettingsManager(IsLocalReviewPreview
            ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AIQuotaBar.ReviewPreview", "settings.json")
            : null);
        var isFirstRun = !_settingsManager.SettingsFileExists;
        _settings = _settingsManager.Load();

        _themeManager = new Themes.ThemeManager(this);
        _themeManager.Apply(_settings.Theme);
        var initialContentWidth = ResponsiveLayoutHelper.ClampWidth(_settings.WidgetWidth);
        var outerWindowWidth = initialContentWidth + 20.0;
        var initialDockMode = isFirstRun ? WidgetDockMode.Floating : _settings.DockMode;
        _appliedDockMode = initialDockMode;

        _viewModel = new WidgetViewModel(appSettings: _settings)
        {
            IsAlwaysOnTop = _settings.IsAlwaysOnTop,
            IsCompactMode = _settings.IsCompactMode,
            WidgetWidth = initialContentWidth,
            DockMode = initialDockMode,
            DockedHorizontalAnchor = _settings.DockedHorizontalAnchor,
            AutoHideDockedBar = _settings.AutoHideDockedBar,
            OpenSettingsRequested = ShowSettingsWindow
        };
        _viewModel.UpdateVisibility(_settings);
        _viewModel.OpenWorkspaceRequested = ShowWorkspace;
        _viewModel.HideProviderRequested = id =>
        {
            _settings.SetProviderVisible(id, false);
            _settingsManager.Save(_settings);
            _viewModel.UpdateVisibility(_settings);
        };
        _workspaceModel = new WorkspaceViewModel(_viewModel, _settings, _settingsManager, new Monetization.UnpackagedProEntitlementService(false));

        double initialLeft;
        double initialTop;

        if (isFirstRun)
        {
            // First run: explicitly centred in the primary monitor working area
            var centeredPos = PositionHelper.GetCenteredPosition(windowWidth: outerWindowWidth, windowHeight: 160);
            initialLeft = centeredPos.Left;
            initialTop = centeredPos.Top;
        }
        else if (initialDockMode == WidgetDockMode.Floating)
        {
            // Returning Floating user: uses safe position fallback
            var safePos = PositionHelper.GetSafePosition(_settings.WindowLeft, _settings.WindowTop, windowWidth: outerWindowWidth);
            initialLeft = safePos.Left;
            initialTop = safePos.Top;
        }
        else
        {
            // Returning Docked user: use saved raw WPF floating coordinates directly to establish monitor affinity without PositionHelper clamping
            var hostPos = DockingHelper.ResolveInitialDockedHostPosition(_settings.WindowLeft, _settings.WindowTop);
            initialLeft = hostPos.Left;
            initialTop = hostPos.Top;
        }

        _window = new WidgetWindow
        {
            DataContext = _viewModel,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Width = outerWindowWidth,
            Left = initialLeft,
            Top = initialTop,
            OpenSettingsRequested = ShowSettingsWindow
        };


        // Create HWND at initial host coordinates so MonitorFromWindow accurately resolves the target monitor
        var handle = new WindowInteropHelper(_window).EnsureHandle();
        _hotkey = new Platform.GlobalHotkeyManager(HwndSource.FromHwnd(handle)!, ToggleHotkey);
        _hotkey.Configure(!IsLocalReviewPreview && _settings.GlobalHotkeyEnabled, _settings.GlobalHotkeyPreset);
        _workspaceModel.LiveOptionsChanged += OnWorkspaceOptionsChanged;
        ApplyGhost();

        if (!isFirstRun && _settings.FloatingAnchor is { } startAnchor)
            _window.RestoreAnchor(startAnchor, outerWindowWidth, 160);
        if (isFirstRun)
        {
            _window.EnableFirstRunAutoCentering();
        }

        if (initialDockMode != WidgetDockMode.Floating)
        {
            _window.ApplyDockMode(initialDockMode);
        }

        // Persist position and width when moved or resized (Floating mode only)
        _window.SizeOrPositionChanged = (left, top, width) =>
        {
            if (_settings != null && _settingsManager != null && _appliedDockMode == WidgetDockMode.Floating)
            {
                _settings.FloatingAnchor = _window.CaptureFloatingAnchor();
                _settings.WindowLeft = left;
                _settings.WindowTop = top;
                _settings.WidgetWidth = width;
                _settingsManager.Save(_settings);
            }
        };

        // Persist settings when changed
        _viewModel.AlwaysOnTopChanged = isTopmost =>
        {
            if (_settings != null && _settingsManager != null)
            {
                _settings.IsAlwaysOnTop = isTopmost;
                _settingsManager.Save(_settings);
            }
        };

        _viewModel.CompactModeChanged = isCompact =>
        {
            if (_settings != null && _settingsManager != null)
            {
                _settings.IsCompactMode = isCompact;
                _settingsManager.Save(_settings);
            }
        };

        _viewModel.DockedHorizontalAnchorChanged = anchor =>
        {
            if (_settings != null && _settingsManager != null)
            {
                _settings.DockedHorizontalAnchor = anchor;
                _settingsManager.Save(_settings);
            }
        };

        _viewModel.AutoHideDockedBarChanged = autoHide =>
        {
            if (_settings != null && _settingsManager != null)
            {
                _settings.AutoHideDockedBar = autoHide;
                _settingsManager.Save(_settings);
            }
        };

        _viewModel.DockModeChanged = mode =>
        {
            if (_settings != null && _settingsManager != null && _window != null)
            {
                var previousMode = _appliedDockMode;
                _appliedDockMode = mode;
                if (mode != WidgetDockMode.Floating) DisableGhost();
                ApplyGhost();

                if (mode != WidgetDockMode.Floating)
                {
                    // If transitioning FROM Floating mode, capture the floating geometry BEFORE applying dock changes
                    if (previousMode == WidgetDockMode.Floating)
                    {
                        _settings.FloatingAnchor = _window.CaptureFloatingAnchor();
                        _settings.WindowLeft = _window.Left;
                        _settings.WindowTop = _window.Top;
                        _settings.WidgetWidth = _window.WidgetContentWidth;
                    }

                    _settings.DockMode = mode;
                    _settings.DockedHorizontalAnchor = _viewModel.DockedHorizontalAnchor;
                    _settingsManager.Save(_settings);

                    _window.ApplyDockMode(mode);
                }
                else
                {
                    // Returning to floating: restore saved floating geometry
                    _settings.DockMode = WidgetDockMode.Floating;
                    _settingsManager.Save(_settings);

                    _window.ApplyDockMode(
                        WidgetDockMode.Floating,
                        restoreFloatingLeft: _settings.WindowLeft,
                        restoreFloatingTop: _settings.WindowTop,
                        restoreFloatingWidth: _settings.WidgetWidth);
                    if (_settings.FloatingAnchor is { } anchor)
                        _window.RestoreAnchor(anchor, _window.Width, _window.ActualHeight);
                }
            }
        };

        // Initialize system tray icon with centralised ShowMainWindow restore path
        _trayManager = new TrayManager(
            _viewModel,
            showWindowAction: ShowMainWindow,
            showSettingsAction: ShowSettingsWindow,
            exitAction: () => Shutdown(),
            startWithWindowsChanged: enabled =>
            {
                if (_settings != null && _settingsManager != null)
                {
                    _settings.StartWithWindows = enabled;
                    _settingsManager.Save(_settings);
                }
            },
            isNotificationsEnabled: () => _settings?.LowQuotaNotificationsEnabled ?? true);

        _trayManager.SetMute = _workspaceModel.SetLiveMute;
        _trayManager.ToggleGhost = _workspaceModel.ToggleLiveGhost;
        _trayManager.GhostActive = () => _ghostActive;
        _trayManager.CanToggleGhost = () => _viewModel.IsPro && _viewModel.IsFloatingMode && !_window.IsSettingsOpen;
        _workspaceModel.TestAlertRequested += _trayManager.TestAlert;
        _trayManager.TraySettings = _settings;
        _trayManager.SaveTraySettings = () =>
        {
            _settingsManager.Save(_settings);
            if (_settingsWindow?.DataContext is SettingsViewModel vm) vm.RefreshTrayChoices();
        };
        _trayManager.RefreshTraySettings();
        _trayManager.AlertSettings = _settings;
        _trayManager.SaveAlertSettings = () => _settingsManager!.Save(_settings!);
        _trayManager.Activity += _workspaceModel.RecordActivity;

        _powerResumeCoordinator = new PowerResumeCoordinator(
            refreshAction: () => _viewModel != null ? _viewModel.RefreshAllAsync() : Task.CompletedTask,
            dispatcher: Dispatcher,
            resumeDelay: TimeSpan.FromSeconds(8));
        _powerResumeCoordinator.Start();

        _viewModel.Start();

        if (isFirstRun)
        {
            _window.Measure(new System.Windows.Size(outerWindowWidth, double.PositiveInfinity));
            _window.Arrange(new System.Windows.Rect(0, 0, outerWindowWidth, _window.DesiredSize.Height));
            _window.UpdateLayout();
            _window.RecenterInPrimaryWorkingArea();
        }

        _window.WindowState = WindowState.Normal;
        _window.Show();
        _window.Activate();
        if (IsLocalReviewPreview) ShowWorkspace(null);
    }

    /// <summary>
    /// Canonical application-level restore and activation method.
    /// Safely brings the AIQuotaBar widget to the foreground across floating and docked modes,
    /// recovering off-screen windows while preserving valid user placements.
    /// </summary>
    public void ShowMainWindow()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(ShowMainWindow);
            return;
        }

        if (_window == null)
        {
            return;
        }

        DisableGhost();
        // 1. Ensure window is visible
        if (!_window.IsVisible)
        {
            _window.Show();
        }

        // 2. Restore minimized state
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        // 3. Floating vs Docked layout handling
        if (_appliedDockMode == WidgetDockMode.Floating)
        {
            var outerWidth = _window.ActualWidth > 0 ? _window.ActualWidth : (_window.Width > 0 ? _window.Width : 350.0);
            var outerHeight = _window.ActualHeight > 0 ? _window.ActualHeight : (_window.Height > 0 ? _window.Height : 160.0);

            var physicallyVisible = _window.IsPhysicallyVisible();
            var (safeLeft, safeTop) = physicallyVisible switch
            {
                true => (_window.Left, _window.Top),
                false => PositionHelper.GetSafePosition(null, null, outerWidth, outerHeight),
                null => PositionHelper.EnsureWindowVisible(_window.Left, _window.Top, outerWidth, outerHeight)
            };

            if (physicallyVisible == false || Math.Abs(_window.Left - safeLeft) > 1.0 || Math.Abs(_window.Top - safeTop) > 1.0)
            {
                _window.Left = safeLeft;
                _window.Top = safeTop;
                if (physicallyVisible == false)
                    _window.RestoreAnchor(new Settings.FloatingMonitorAnchor("", 0, 0), outerWidth, outerHeight);

                if (_settings != null && _settingsManager != null)
                {
                    _settings.FloatingAnchor = _window.CaptureFloatingAnchor();
                    _settings.WindowLeft = safeLeft;
                    _settings.WindowTop = safeTop;
                    _settingsManager.Save(_settings);
                }
            }

            _window.UpdateDynamicWorkAreaBounds();
        }
        else
        {
            _window.ForceDockExpanded();
            _window.ReanchorDockedWindow();
        }

        // 4. Bring forward from explicit user invocation
        _window.Activate();
        _window.Focus();
    }

    private void ApplyGhost()
    {
        if (_window == null || _settings == null || _viewModel == null) return;
        bool allowed = Platform.GhostMode.Allowed(_settings.GhostModeEnabled, _viewModel.IsPro, _appliedDockMode, _window.IsSettingsOpen);
        _ghostActive = Platform.GhostMode.Apply(new WindowInteropHelper(_window).Handle, allowed);
    }

    private void DisableGhost()
    {
        if (_settings?.GhostModeEnabled != true) return;
        _settings.GhostModeEnabled = false;
        _settingsManager?.Save(_settings);
        ApplyGhost();
        _workspaceModel?.RefreshControls();
    }

    private void OnWorkspaceOptionsChanged()
    {
        ApplyGhost();
        if (_settingsWindow?.DataContext is SettingsViewModel vm) vm.UpdateAlertOptions();
    }

    private void ToggleHotkey()
    {
        if (_window == null || _viewModel == null) return;
        if (_ghostActive) { ShowMainWindow(); return; }
        if (_viewModel.IsAutoHideActive && _window.IsVisible && !_window.IsSettingsOpen)
        {
            if (_viewModel.IsDockCollapsed) _window.RevealFromShortcut();
            else { _viewModel.IsDockCollapsed = true; _window.ReanchorDockedWindow(); }
            return;
        }
        if (_viewModel.IsFloatingMode && _window.IsActive && !_window.IsSettingsOpen) _window.Hide();
        else ShowMainWindow();
    }

    private void ShowWorkspace(string? destination)
    {
        if (_workspaceModel == null) return;
        if (_workspace == null)
        {
            _workspace = new WorkspaceWindow(_workspaceModel);
            _workspace.Closed += (_, _) => _workspace = null;
        }
        _workspace.Navigate(destination);
        _workspace.Show();
        if (_workspace.WindowState == WindowState.Minimized) _workspace.WindowState = WindowState.Normal;
        _workspace.Activate();
    }

    private SettingsWindow? _settingsWindow;

    private void ShowSettingsWindow()
    {
        if (_settings == null || _settingsManager == null || _viewModel == null)
        {
            return;
        }

        if (_settingsWindow == null || !_settingsWindow.IsLoaded)
        {
            if (_window != null)
            {
                _window.IsSettingsOpen = true;
                DisableGhost();
                _window.ForceDockExpanded();
            }

            var settingsVm = new SettingsViewModel(_settings, _settingsManager, _viewModel);
            settingsVm.NotificationSettingsChanged = () => _workspaceModel?.RefreshControls();
            settingsVm.SettingsImported = () =>
            {
                _workspaceModel?.RefreshControls();
                if (_viewModel.IsFloatingMode && _window != null)
                {
                    _window.Width = ResponsiveLayoutHelper.ClampWidth(_settings.WidgetWidth) + 20;
                    _window.UpdateDynamicWorkAreaBounds();
                }
                ApplyGhost();
            };
            settingsVm.HotkeyStatus = _hotkey?.Status ?? "Shortcut off.";
            settingsVm.DesktopSettingsChanged = () =>
            {
                _viewModel.RefreshWidgetScale();
                if (!_viewModel.IsFloatingMode) _window?.ReanchorDockedWindow();
                _trayManager?.RefreshTraySettings();
                _themeManager?.Apply(_settings.Theme);
                _hotkey?.Configure(!IsLocalReviewPreview && _settings.GlobalHotkeyEnabled, _settings.GlobalHotkeyPreset);
                return _hotkey?.Status ?? "Shortcut off.";
            };
            _settingsWindow = new SettingsWindow
            {
                DataContext = settingsVm,
                Owner = _window
            };
                _settingsWindow.Closed += (s, e) =>
            {
                if (_window != null)
                {
                    _window.IsSettingsOpen = false;
                    ApplyGhost();
                }
                settingsVm.Dispose();
                _settingsWindow = null;
            };
            _settingsWindow.Show();
        }
        else
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }
            _settingsWindow.Activate();
            _settingsWindow.Focus();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_settings != null && _settingsManager != null)
        {
            // Only overwrite floating Left/Top/Width if currently in Floating mode!
            if (_appliedDockMode == WidgetDockMode.Floating && _window != null && _window.WindowState == WindowState.Normal)
            {
                _settings.FloatingAnchor = _window.CaptureFloatingAnchor();
                _settings.WindowLeft = _window.Left;
                _settings.WindowTop = _window.Top;
                _settings.WidgetWidth = _window.WidgetContentWidth;
            }

            _settings.DockMode = _appliedDockMode;
            if (_viewModel != null)
            {
                _settings.DockedHorizontalAnchor = _viewModel.DockedHorizontalAnchor;
                _settings.AutoHideDockedBar = _viewModel.AutoHideDockedBar;
            }
            _settingsManager.Save(_settings);
        }

        _hotkey?.Dispose();
        _themeManager?.Dispose();
        _powerResumeCoordinator?.Dispose();
        _trayManager?.Dispose();
        _workspaceModel?.Dispose();
        _viewModel?.Dispose();

        _instance?.Dispose();
        base.OnExit(e);
    }
}
