namespace AIQuotaBar.App.ViewModels;

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using AIQuotaBar.App.Layout;
using AIQuotaBar.App.Providers;
using AIQuotaBar.App.Settings;
using AIQuotaBar.Core.Interfaces;
using AIQuotaBar.Core.Models;

public sealed class ProviderSectionViewModel : ViewModelBase, IDisposable
{
    private readonly IUsageProvider _provider;
    private readonly TimeSpan _refreshInterval;
    private readonly string? _shortDisplayName;
    private readonly string _accentColor;
    private readonly Func<string?>? _executableOverrideError;
    private long? _lastRefreshLatencyMilliseconds;
    private CancellationTokenSource? _currentRefreshCts;
    private TaskCompletionSource? _pendingPoll;
    private bool _disposed;
    private WidgetLayoutMode _layoutMode = WidgetLayoutMode.Full;

    private ProviderDiscoveryStatus _discoveryStatus = ProviderDiscoveryStatus.Unknown;
    private bool _isCompactMode;
    private bool _isVisibleByPreference = true;
    private bool _isLoading;
    private string _providerName;
    private string? _accountPlan;
    private ProviderStatus _status = ProviderStatus.Available;
    private string? _statusMessage;
    private DateTimeOffset? _lastRefreshedAt;
    private DateTimeOffset? _lastSuccessfulRefreshAt;
    private DateTimeOffset? _lastPollAttemptAt;
    private bool _isQuotaStale;
    private string? _accountScope;
    private AppSettings? _lastSettings;
    private readonly List<QuotaWindowViewModel> _allWindows = new();

    internal ProviderSnapshot? LastSnapshot { get; private set; }
    internal bool IsAuthOnly => ProviderId == "claude-code" && Status == ProviderStatus.Unavailable &&
        (StatusMessage?.Contains("Automatic quota is unavailable", StringComparison.OrdinalIgnoreCase) == true ||
         StatusMessage?.Contains("Connect Claude Code live quota", StringComparison.OrdinalIgnoreCase) == true);

    public string ProviderId => _provider.Id;
    public IUsageProvider Provider => _provider;
    public TimeSpan RefreshInterval => _refreshInterval;

    public event Action? SnapshotApplied;

    public ProviderDiscoveryStatus DiscoveryStatus
    {
        get => _discoveryStatus;
        set
        {
            if (SetProperty(ref _discoveryStatus, value))
            {
                OnPropertyChanged(nameof(IsProviderDetected));
                OnPropertyChanged(nameof(IsProviderNotDetected));
                OnPropertyChanged(nameof(ShouldDisplayInWidget));
            }
        }
    }

    public bool IsProviderDetected => DiscoveryStatus == ProviderDiscoveryStatus.Detected;
    public bool IsProviderNotDetected => DiscoveryStatus == ProviderDiscoveryStatus.NotDetected;

    public bool IsVisibleByPreference
    {
        get => _isVisibleByPreference;
        set
        {
            if (SetProperty(ref _isVisibleByPreference, value))
            {
                OnPropertyChanged(nameof(ShouldDisplayInWidget));
            }
        }
    }

    public bool ShouldDisplayInWidget =>
        IsVisibleByPreference &&
        DiscoveryStatus != ProviderDiscoveryStatus.NotDetected &&
        DiscoveryStatus != ProviderDiscoveryStatus.Checking &&
        (VisibleWindows.Count > 0 || (_allWindows.Count == 0 && (HasStatusMessage || AvailableBankedResetsCount > 0 || PrepaidBalanceLabel != null || IsLoading)));

    public bool IsCompactMode
    {
        get => _isCompactMode;
        set
        {
            if (SetProperty(ref _isCompactMode, value))
            {
                OnPropertyChanged(nameof(ShowAccountPlan));
            }
        }
    }

    public WidgetLayoutMode LayoutMode
    {
        get => _layoutMode;
        set
        {
            if (_layoutMode != value)
            {
                _layoutMode = value;
                OnPropertyChanged(nameof(LayoutMode));
                OnPropertyChanged(nameof(DisplayProviderName));
                OnPropertyChanged(nameof(ShowAccountPlan));
                OnPropertyChanged(nameof(CardPadding));
                OnPropertyChanged(nameof(ShowBankedResets));
                foreach (var window in _allWindows)
                {
                    window.LayoutMode = value;
                }
            }
        }
    }

    public Thickness CardPadding => _layoutMode == WidgetLayoutMode.Micro ? new Thickness(5, 5, 5, 5) : new Thickness(8, 6, 8, 6);

    public string ProviderAccentColor => _accentColor;

    public string ProviderName
    {
        get => _providerName;
        private set
        {
            if (SetProperty(ref _providerName, value))
            {
                OnPropertyChanged(nameof(DisplayProviderName));
            }
        }
    }

    public string DisplayProviderName => ProviderLabelFormatter.Format(ProviderName, _layoutMode);

    public string ShortDisplayName => _shortDisplayName ?? ProviderName;

    public string DockedDisplayName => ShortDisplayName;

    public int AvailableBankedResetsCount => LastSnapshot?.AvailableBankedResetCount(DateTimeOffset.Now) ?? 0;
    public bool ShowBankedResets => AvailableBankedResetsCount > 0 && LayoutMode != WidgetLayoutMode.Micro;
    public string BankedResetLabel => AvailableBankedResetsCount == 1 ? "⚡ 1 reset" : $"⚡ {AvailableBankedResetsCount} resets";
    public string? PrepaidBalanceLabel => LastSnapshot?.PrepaidBalanceLabel;
    public string BankedResetTooltip
    {
        get
        {
            var now = DateTimeOffset.Now;
            var details = LastSnapshot?.BankedResets.Where(c => c.IsAvailable(now))
                .Select(c => $"{c.Title} · {new BankedResetRow(ProviderId, ProviderName, c, now).Expiry}").ToList() ?? [];
            if (details.Count < AvailableBankedResetsCount) details.Add("Some expiry details have not been reported.");
            return string.Join(Environment.NewLine, details);
        }
    }

    private void NotifyCredits()
    {
        OnPropertyChanged(nameof(AvailableBankedResetsCount));
        OnPropertyChanged(nameof(ShowBankedResets));
        OnPropertyChanged(nameof(BankedResetLabel));
        OnPropertyChanged(nameof(BankedResetTooltip));
        OnPropertyChanged(nameof(PrepaidBalanceLabel));
    }

    public string? AccountPlan
    {
        get => _accountPlan;
        private set
        {
            if (SetProperty(ref _accountPlan, value))
            {
                OnPropertyChanged(nameof(HasAccountPlan));
                OnPropertyChanged(nameof(ShowAccountPlan));
            }
        }
    }

    public bool HasAccountPlan => !string.IsNullOrWhiteSpace(AccountPlan);
    public bool ShowAccountPlan => _layoutMode == WidgetLayoutMode.Full && !_isCompactMode && HasAccountPlan && !string.Equals(ProviderName, AccountPlan, StringComparison.OrdinalIgnoreCase);

    public ProviderStatus Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(IsAvailable));
                OnPropertyChanged(nameof(HasError));
                OnPropertyChanged(nameof(StaleStatusText));
            }
        }
    }

    public bool IsAvailable => Status == ProviderStatus.Available;
    public bool HasError => Status != ProviderStatus.Available;

    public string? StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
                OnPropertyChanged(nameof(ShowStatusCard));
                OnPropertyChanged(nameof(ShouldDisplayInWidget));
                OnPropertyChanged(nameof(StaleStatusText));
            }
        }
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public bool IsQuotaStale
    {
        get => _isQuotaStale;
        private set
        {
            if (SetProperty(ref _isQuotaStale, value))
            {
                OnPropertyChanged(nameof(ShowStaleIndicator));
                OnPropertyChanged(nameof(ShowStatusCard));
                OnPropertyChanged(nameof(StaleStatusText));
            }
        }
    }

    public bool ShowStaleIndicator => IsQuotaStale && HasVisibleWindows;
    public bool ShowStatusCard => HasStatusMessage && !HasVisibleWindows;
    public string StaleStatusText => StatusMessage?.Contains("polling paused", StringComparison.OrdinalIgnoreCase) == true
        ? "Quota polling paused · showing last update"
        : Status == ProviderStatus.Timeout
        ? "Refresh timed out · showing last update"
        : "Refresh failed · showing last update";

    public string StaleDetails => LastSuccessfulRefreshAt is { } read
        ? $"Quota last read {read.ToLocalTime():g}. The latest check could not verify this account or allowance."
        : "The latest check could not verify this account or allowance.";


    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(ShouldDisplayInWidget));
            }
        }
    }

    public DateTimeOffset? LastRefreshedAt
    {
        get => _lastRefreshedAt;
        private set
        {
            if (SetProperty(ref _lastRefreshedAt, value)) OnPropertyChanged(nameof(LastPollText));
        }
    }

    public DateTimeOffset? LastSuccessfulRefreshAt
    {
        get => _lastSuccessfulRefreshAt;
        private set
        {
            if (SetProperty(ref _lastSuccessfulRefreshAt, value))
            {
                OnPropertyChanged(nameof(LastPollText));
                OnPropertyChanged(nameof(StaleDetails));
            }
        }
    }

    public long? LastRefreshLatencyMilliseconds
    {
        get => _lastRefreshLatencyMilliseconds;
        private set
        {
            if (SetProperty(ref _lastRefreshLatencyMilliseconds, value)) OnPropertyChanged(nameof(LastPollText));
        }
    }

    public string LastPollText
    {
        get
        {
            var data = LastSuccessfulRefreshAt is { } success && HasWindows
                ? $"Quota read {success.ToLocalTime():t}" : "No current quota reading";
            var attemptedAt = _lastPollAttemptAt ?? LastRefreshedAt;
            return attemptedAt is { } attempt
                ? $"{data} • Last attempt {attempt.ToLocalTime():t}" +
                    (LastRefreshLatencyMilliseconds is { } latency ? $" ({latency} ms)" : "")
                : "Not polled yet";
        }
    }

    public IReadOnlyList<QuotaWindowViewModel> AllWindows => _allWindows;
    public ObservableCollection<QuotaWindowViewModel> Windows { get; } = new();
    public ObservableCollection<QuotaWindowViewModel> VisibleWindows { get; } = new();
    public bool HasWindows => Windows.Count > 0;
    public bool HasVisibleWindows => VisibleWindows.Count > 0;

    public ProviderSectionViewModel(
        IUsageProvider provider,
        TimeSpan refreshInterval,
        string? shortDisplayName = null,
        string? accentColor = null,
        ProviderDiscoveryStatus initialDiscoveryStatus = ProviderDiscoveryStatus.Detected,
        Func<string?>? executableOverrideError = null)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _refreshInterval = refreshInterval;
        _providerName = provider.DisplayName;

        _shortDisplayName = shortDisplayName ?? provider.DisplayName;
        _accentColor = !string.IsNullOrWhiteSpace(accentColor)
            ? accentColor
            : "#6B7280";
        _discoveryStatus = initialDiscoveryStatus;
        _executableOverrideError = executableOverrideError;
    }

    public ProviderSectionViewModel(
        IUsageProvider provider,
        TimeSpan refreshInterval,
        string? shortDisplayName,
        ProviderDiscoveryStatus initialDiscoveryStatus)
        : this(provider, refreshInterval, shortDisplayName, null, initialDiscoveryStatus)
    {
    }

    public void ApplyDiscoveryStatus(ProviderDiscoveryStatus status, string? safeMessage = null)
    {
        var wasDetectedOrHasWindows = _discoveryStatus == ProviderDiscoveryStatus.Detected || _allWindows.Count > 0;
        DiscoveryStatus = status;

        if (status == ProviderDiscoveryStatus.NotDetected)
        {
            _currentRefreshCts?.Cancel();
            _currentRefreshCts?.Dispose();
            _currentRefreshCts = null;

            if (wasDetectedOrHasWindows)
            {
                void Clear()
                {
                    LastSnapshot = null;
                    NotifyCredits();
                    _allWindows.Clear();
                    Windows.Clear();
                    VisibleWindows.Clear();
                    AccountPlan = null;
                    Status = ProviderStatus.Unavailable;
                    StatusMessage = null;
                    _lastPollAttemptAt = null;
        LastRefreshedAt = null;
        OnPropertyChanged(nameof(LastPollText));
                    LastSuccessfulRefreshAt = null;
                    IsQuotaStale = false;

                    OnPropertyChanged(nameof(HasWindows));
                    OnPropertyChanged(nameof(HasVisibleWindows));
                    OnPropertyChanged(nameof(HasAccountPlan));
                    OnPropertyChanged(nameof(HasStatusMessage));
                    OnPropertyChanged(nameof(ShowStatusCard));
                    OnPropertyChanged(nameof(ShowStaleIndicator));
                    OnPropertyChanged(nameof(ShouldDisplayInWidget));
                }

                if (Application.Current?.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
                {
                    Application.Current.Dispatcher.Invoke(Clear);
                }
                else
                {
                    Clear();
                }
            }
        }
        else if (status == ProviderDiscoveryStatus.Error)
        {
            Status = ProviderStatus.Unavailable;
            StatusMessage = safeMessage ?? "Local provider check encountered an error.";
        }
    }

    internal void InvalidatePendingPoll()
    {
        var previous = _currentRefreshCts;
        _currentRefreshCts = null;
        previous?.Cancel();
        IsLoading = false;
        IsQuotaStale = _allWindows.Count > 0;
    }

    internal Task TestQuotaAsync(CancellationToken token) => IsLoading && _pendingPoll is { } pending
        ? pending.Task.WaitAsync(token) : RefreshAsync(token);

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || IsLoading || DiscoveryStatus == ProviderDiscoveryStatus.NotDetected)
        {
            return;
        }

        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingPoll = pending;
        IsLoading = true;
        _currentRefreshCts?.Cancel();
        _currentRefreshCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _currentRefreshCts = cts;
        var elapsed = Stopwatch.StartNew();

        try
        {
            var configuredPathError = _executableOverrideError?.Invoke();
            var snapshot = configuredPathError is not null
                ? new ProviderSnapshot(ProviderId, ProviderName, ProviderStatus.Error, configuredPathError)
                : await _provider.GetUsageAsync(cts.Token).ConfigureAwait(true);

            if (!_disposed && !cts.IsCancellationRequested && ReferenceEquals(_currentRefreshCts, cts) && DiscoveryStatus != ProviderDiscoveryStatus.NotDetected)
            {
                if (snapshot.Status != ProviderStatus.Cancelled) _lastPollAttemptAt = DateTimeOffset.Now;
                ApplySnapshot(snapshot);
                OnPropertyChanged(nameof(LastPollText));
                if (configuredPathError != null) StatusMessage = configuredPathError;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || cts.IsCancellationRequested)
        {
            // Intentional cancellation
        }
        catch (Exception)
        {
            if (!_disposed && !cts.IsCancellationRequested && ReferenceEquals(_currentRefreshCts, cts) && DiscoveryStatus != ProviderDiscoveryStatus.NotDetected)
            {
                _lastPollAttemptAt = DateTimeOffset.Now;
                ApplySnapshot(new ProviderSnapshot(ProviderId, ProviderName, ProviderStatus.Error));
                OnPropertyChanged(nameof(LastPollText));

            }
        }
        finally
        {
            elapsed.Stop();
            cts.Dispose();
            if (ReferenceEquals(_pendingPoll, pending)) _pendingPoll = null;
            if (ReferenceEquals(_currentRefreshCts, cts))
            {
                LastRefreshLatencyMilliseconds = elapsed.ElapsedMilliseconds;
                _currentRefreshCts = null;
                IsLoading = false;
                OnPropertyChanged(nameof(ShouldDisplayInWidget));
            }
            pending.TrySetResult();
        }
    }

    public void RefreshCountdown()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var window in _allWindows)
        {
            window.RefreshCountdown();
        }
        NotifyCredits();
        OnPropertyChanged(nameof(LastPollText));
    }

    public void ApplySnapshot(ProviderSnapshot snapshot)
    {
        if (_disposed || DiscoveryStatus == ProviderDiscoveryStatus.NotDetected)
        {
            return;
        }

        void Apply()
        {
            if (_disposed || DiscoveryStatus == ProviderDiscoveryStatus.NotDetected)
            {
                return;
            }

            if (_discoveryStatus is ProviderDiscoveryStatus.Checking or ProviderDiscoveryStatus.Unknown)
            {
                DiscoveryStatus = ProviderDiscoveryStatus.Detected;
            }

            if (snapshot.Status != ProviderStatus.Cancelled)
            {
                LastSnapshot = snapshot;
                NotifyCredits();
            }
            // Cancellation never changes entitlement or cached-account state.
            if (snapshot.Status != ProviderStatus.Cancelled && snapshot.AccountScope != null)
            {
                if (_accountScope != null && !string.Equals(_accountScope, snapshot.AccountScope, StringComparison.Ordinal))
                {
                    _allWindows.Clear();
                    Windows.Clear();
                    VisibleWindows.Clear();
                    LastSuccessfulRefreshAt = null;
                    AccountPlan = null;
                    IsQuotaStale = false;
                    OnPropertyChanged(nameof(HasWindows));
                    OnPropertyChanged(nameof(HasVisibleWindows));
                }
                _accountScope = snapshot.AccountScope;
            }

            if (snapshot.Status == ProviderStatus.Available && snapshot.Windows.Count > 0)
            {
                ProviderName = snapshot.ProviderDisplayName;
                AccountPlan = snapshot.AccountPlan;
                Status = ProviderStatus.Available;
                StatusMessage = snapshot.StatusMessage;
                LastRefreshedAt = snapshot.Timestamp;
                LastSuccessfulRefreshAt = snapshot.Timestamp;
                IsQuotaStale = false;

                _allWindows.Clear();
                Windows.Clear();
                foreach (var window in snapshot.Windows)
                {
                    var windowVm = new QuotaWindowViewModel(window, ProviderId)
                    {
                        LayoutMode = _layoutMode
                    };
                    _allWindows.Add(windowVm);
                    Windows.Add(windowVm);
                }

                ApplyVisibilityFilterInternal(_lastSettings);
                OnPropertyChanged(nameof(HasWindows));
            }
            else if (snapshot.Status == ProviderStatus.Available && snapshot.Windows.Count == 0)
            {
                // Available without finite quota windows (e.g. usage-based API key billing)
                ProviderName = snapshot.ProviderDisplayName;
                AccountPlan = snapshot.AccountPlan;
                Status = ProviderStatus.Available;
                StatusMessage = snapshot.StatusMessage;
                LastRefreshedAt = snapshot.Timestamp;
                // Do not update LastSuccessfulRefreshAt because no finite quota observation occurred
                IsQuotaStale = false;

                _allWindows.Clear();
                Windows.Clear();
                VisibleWindows.Clear();

                OnPropertyChanged(nameof(HasWindows));
                OnPropertyChanged(nameof(HasVisibleWindows));
                OnPropertyChanged(nameof(ShouldDisplayInWidget));
            }
            else if (snapshot.Status is ProviderStatus.Timeout or ProviderStatus.Error)
            {
                LastRefreshedAt = snapshot.Timestamp;

                if (_allWindows.Count > 0)
                {
                    // Transient technical failure: preserve last-known-good quota windows
                    Status = snapshot.Status;
                    IsQuotaStale = true;
                    StatusMessage = snapshot.StatusMessage?.Contains("polling paused", StringComparison.OrdinalIgnoreCase) == true
                        ? snapshot.StatusMessage
                        : snapshot.Status == ProviderStatus.Timeout
                            ? "Refresh timed out · showing last update"
                            : "Refresh failed · showing last update";

                    ApplyVisibilityFilterInternal(_lastSettings);
                }
                else
                {
                    // Transient failure with no prior success
                    _allWindows.Clear();
                    Windows.Clear();
                    VisibleWindows.Clear();
                    IsQuotaStale = false;
                    Status = snapshot.Status;
                    StatusMessage = snapshot.StatusMessage ?? (snapshot.Status == ProviderStatus.Timeout
                        ? "Provider did not respond"
                        : $"Unable to communicate with {ProviderName}");

                    OnPropertyChanged(nameof(HasWindows));
                    OnPropertyChanged(nameof(HasVisibleWindows));
                    OnPropertyChanged(nameof(ShouldDisplayInWidget));
                }
            }
            else if (snapshot.Status == ProviderStatus.Cancelled)
            {
                // Cancellation is control-flow / transport state, NOT a semantic entitlement change.
                if (_allWindows.Count > 0)
                {
                    // Preserve existing last-known-good quota windows, AccountPlan, and freshness state
                    return;
                }
                else
                {
                    _allWindows.Clear();
                    Windows.Clear();
                    VisibleWindows.Clear();
                    IsQuotaStale = false;
                    Status = ProviderStatus.Cancelled;
                    StatusMessage = null;

                    OnPropertyChanged(nameof(HasWindows));
                    OnPropertyChanged(nameof(HasVisibleWindows));
                    OnPropertyChanged(nameof(ShouldDisplayInWidget));
                }
            }
            else
            {
                // Semantic state change (Unauthenticated, Unavailable without finite quota)
                _allWindows.Clear();
                Windows.Clear();
                VisibleWindows.Clear();
                IsQuotaStale = false;
                LastSuccessfulRefreshAt = null;

                ProviderName = snapshot.ProviderDisplayName;
                AccountPlan = snapshot.AccountPlan;
                Status = snapshot.Status;
                StatusMessage = snapshot.StatusMessage;
                LastRefreshedAt = snapshot.Timestamp;

                OnPropertyChanged(nameof(HasWindows));
                OnPropertyChanged(nameof(HasVisibleWindows));
                OnPropertyChanged(nameof(ShouldDisplayInWidget));
            }
        }

        if (Application.Current?.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
        {
            Application.Current.Dispatcher.Invoke(Apply);
        }
        else
        {
            Apply();
        }

        if (DiscoveryStatus != ProviderDiscoveryStatus.NotDetected)
        {
            SnapshotApplied?.Invoke();
        }
    }

    public void ApplyVisibilityFilter(AppSettings? settings)
    {
        _lastSettings = settings;
        ApplyVisibilityFilterInternal(settings);
    }

    private void ApplyVisibilityFilterInternal(AppSettings? settings)
    {
        void Filter()
        {
            if (settings != null)
            {
                IsVisibleByPreference = settings.IsProviderVisible(ProviderId);
            }

            VisibleWindows.Clear();
            foreach (var window in _allWindows)
            {
                var isVisible = settings == null || settings.IsQuotaWindowVisible(ProviderId, window.Id);
                if (isVisible)
                {
                    VisibleWindows.Add(window);
                }
            }

            OnPropertyChanged(nameof(HasVisibleWindows));
            OnPropertyChanged(nameof(ShouldDisplayInWidget));
        }

        if (Application.Current?.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
        {
            Application.Current.Dispatcher.Invoke(Filter);
        }
        else
        {
            Filter();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        _currentRefreshCts?.Cancel();
        _currentRefreshCts?.Dispose();
        _currentRefreshCts = null;

        IsLoading = false;
    }
}
