using System.Collections.ObjectModel;
using AIQuotaBar.App.Monetization;
using AIQuotaBar.App.Pro;
using AIQuotaBar.App.Settings;
using AIQuotaBar.App.Providers;
using AIQuotaBar.Core.Utils;
using AIQuotaBar.App.Tray;
using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.App.ViewModels;

internal sealed class WorkspaceViewModel : ViewModelBase, IDisposable
{
    private readonly WidgetViewModel _widget;
    public WidgetViewModel OverviewWidget => _widget;
    private readonly SettingsManager _manager;
    private readonly AppSettings _settings;
    internal IProEntitlementService Entitlement { get; }
    private readonly string _historyPath;
    private ActivityLogStorage? _activityStore;
    private HistorySeries? _comparisonSeries;
    private bool _compare;
    internal event Action? LiveOptionsChanged;
    internal event Action? TestAlertRequested;
    public bool ShowPreview => !CanExplore;
    public bool ShowUpgrade => !IsPro;
    public bool CanSaveReserve => IsPro && !IsSample && SelectedReserveWindow is { } row && CanPersistReserve(row);
    public bool CanClearReserve => IsPro && !IsSample && _settings.SavedQuotaReserveProvider is not null;
    private string? _reserveWindowKey;
    private string? _demoReserveWindowKey;
    private int? _reservePercent;
    private int _demoReservePercent = 20;
    public IReadOnlyList<int> ReserveChoices { get; } = [10, 15, 20, 25, 30, 40, 50, 60, 75];
    public static string WindowKey(string provider, string window) => $"{provider}/{window}";
    public IReadOnlyList<ReserveWindowOption> ReserveWindows { get; private set; } = [];
    public string? ReserveWindowKey
    {
        get => IsSample ? _demoReserveWindowKey : _reserveWindowKey ??
            (IsPro && _settings.SavedQuotaReserveProvider is { } p && _settings.SavedQuotaReserveWindow is { } w
                ? WindowKey(p, w) : null);
        set
        {
            if (_updatingSelections || value is null || value == ReserveWindowKey ||
                ReserveWindows.All(w => w.Key != value)) return;
            if (IsSample) _demoReserveWindowKey = value; else _reserveWindowKey = value;
            RefreshReserveText();
        }
    }
    public int ReservePercent
    {
        get => IsSample ? _demoReservePercent : _reservePercent ??
            (IsPro && _settings.SavedQuotaReservePercent is { } saved && ReserveChoices.Contains(saved) ? saved : 20);
        set
        {
            if (!ReserveChoices.Contains(value) || ReservePercent == value) return;
            if (IsSample) _demoReservePercent = value; else _reservePercent = value;
            RefreshReserveText();
        }
    }
    private ResetAgendaItem? SelectedReserveWindow => ReserveWindows.FirstOrDefault(w => w.Key == ReserveWindowKey)?.Item;
    public string ReserveResult { get; private set; } = "";
    public string ReserveDetail { get; private set; } = "";
    public string SavedReserveNote { get; private set; } = "";
    public bool ReserveNeedsAttention { get; private set; }

    internal void SaveReserve()
    {
        if (!CanSaveReserve || SelectedReserveWindow is not { } row) return;
        _settings.SavedQuotaReserveProvider = row.ProviderId;
        _settings.SavedQuotaReserveWindow = row.Window.Id;
        _settings.SavedQuotaReservePercent = ReservePercent;
        _manager.Save(_settings);
        RefreshReserveText();
    }

    internal void ClearReserve()
    {
        if (!CanClearReserve) return;
        _settings.SavedQuotaReserveProvider = _settings.SavedQuotaReserveWindow = null;
        _settings.SavedQuotaReservePercent = null;
        _manager.Save(_settings);
        RefreshReserveText();
    }

    private static bool CanPersistReserve(ResetAgendaItem row) => AppSettings.CanSaveQuotaReserveWindow(row.ProviderId, row.Window.Id);

    private void RefreshReserveText()
    {
        RebuildReserveText(Now);
        OnPropertyChanged(nameof(ReserveWindowKey));
        OnPropertyChanged(nameof(ReservePercent));
        OnPropertyChanged(nameof(ReserveResult));
        OnPropertyChanged(nameof(ReserveDetail));
        OnPropertyChanged(nameof(SavedReserveNote));
        OnPropertyChanged(nameof(ReserveNeedsAttention));
        OnPropertyChanged(nameof(CanSaveReserve));
        OnPropertyChanged(nameof(CanClearReserve));
    }

    private void RebuildReserveText(DateTimeOffset now)
    {
        var savedReached = IsSavedReserveReached(now);
        ReserveNeedsAttention = savedReached;
        SavedReserveNote = CanClearReserve
            ? $"Saved locally: keep {_settings.SavedQuotaReservePercent}% back on " +
                (ReserveWindows.FirstOrDefault(w => w.Key == WindowKey(_settings.SavedQuotaReserveProvider!,
                    _settings.SavedQuotaReserveWindow!))?.Label ?? "the saved quota window (waiting for a fresh reading).") +
                (savedReached ? " • Reserve reached" : "")
            : "";
        if (SelectedReserveWindow is not { } row)
        {
            ReserveResult = ReserveWindows.Count == 0 ? "No current quota to plan with" : "Choose a quota window to check";
            ReserveDetail = ReserveWindows.Count == 0
                ? "Connect or refresh a provider. We never calculate a reserve from missing or outdated readings."
                : "Choose the allowance you want to keep back for later.";
            return;
        }
        var rate = CanExplore ? Pace.GetPlanningRate(row.ProviderId, row.Window.Id, now) : null;
        var plan = QuotaReservePlanner.Evaluate(row, now, ReservePercent, TimeSpan.FromHours(1), rate);
        var routeUsable = QuotaAdvisor.IsRouteUsable(row, Readings, now, Threshold, ThresholdFor);
        ReserveNeedsAttention = plan.AtOrBelowReserve || savedReached;
        ReserveResult = plan.AwaitingRefresh ? "Awaiting a reading after reset" :
            plan.AtOrBelowReserve ? $"{row.Window.RemainingPercent:0.#}% left • at or below your {ReservePercent}% reserve" :
            $"{plan.SpendablePoints:0.#} points available above your {ReservePercent}% reserve";
        if (!routeUsable || plan.AwaitingRefresh)
        {
            var alternative = CanExplore ? QuotaAdvisor.BestAvailable(
                Readings.Where(r => r.Snapshot.ProviderId != row.ProviderId), now, Threshold, ThresholdFor) : null;
            ReserveDetail = "This allowance alone does not confirm the route is usable." +
                (alternative is null ? "" : $" Possible alternative: {FormatRoute(alternative)}.");
            return;
        }
        ReserveDetail = !CanExplore ? "Based on this allowance only. Pro adds a saved reserve and a pace estimate from your local readings." :
            plan.AtOrBelowReserve ? "Check an alternative before spending more of this allowance." :
            plan.TimeToReserve is { } estimate
                ? $"At your recent pace, you could reach this reserve in {CountdownFormatter.FormatDuration(estimate)}." :
            plan.ResetWithinHorizon ? "A reset is due in the next hour. Check again once a new reading arrives." :
            row.Window.ResetsAt is null ? "Reset time is unreported. A time estimate is unavailable." :
            rate is not null ? "The recent pace does not put this reserve within a reliable forecast for this window." :
            "Not enough recent, comparable use to estimate when you will reach the reserve.";
    }

    private bool IsSavedReserveReached(DateTimeOffset now)
    {
        if (!CanClearReserve || _settings.SavedQuotaReservePercent is not { } reserve) return false;
        var key = WindowKey(_settings.SavedQuotaReserveProvider!, _settings.SavedQuotaReserveWindow!);
        return ReserveWindows.FirstOrDefault(w => w.Key == key)?.Item is { } row
            && QuotaReservePlanner.Evaluate(row, now, reserve, TimeSpan.FromHours(1)).AtOrBelowReserve;
    }

    public bool Compare { get => _compare; set { if (SetProperty(ref _compare, value)) ChartChanged?.Invoke(); } }
    public HistorySeries? ComparisonSeries
    {
        get => _comparisonSeries;
        set
        {
            if (_updatingSelections) return;
            var selected = value is null ? null : _otherSeries.FirstOrDefault(series => series.Key == value.Key);
            if (value is not null && selected is null) selected = _otherSeries.FirstOrDefault();
            if (ReferenceEquals(_comparisonSeries, selected)) return;
            _comparisonSeries = selected;
            OnPropertyChanged(nameof(ComparisonSeries));
            OnPropertyChanged(nameof(ComparisonSeriesKey));
            ChartChanged?.Invoke();
        }
    }
    // Keep WPF selection on the window's stable key when fresh readings replace the series objects.
    public HistorySeriesKey? SelectedSeriesKey
    {
        get => _series?.Key;
        set
        {
            if (!_updatingSelections && value is { } key && Series.FirstOrDefault(item => item.Key == key) is { } match)
                SelectedSeries = match;
        }
    }

    public HistorySeriesKey? ComparisonSeriesKey
    {
        get => _comparisonSeries?.Key;
        set
        {
            if (!_updatingSelections && value is { } key && _otherSeries.FirstOrDefault(item => item.Key == key) is { } match)
                ComparisonSeries = match;
        }
    }

    public IReadOnlyList<HistorySeries> OtherSeries => _otherSeries;
    public bool Predictive { get => Options.PredictiveAlertsEnabled; set { if (CanExplore && value != Predictive) { Options.PredictiveAlertsEnabled = value; SaveOptions(); } } }
    public bool Sparklines
    {
        get => Options.ShowMiniSparklines;
        set { if (CanExplore && value != Sparklines) { Options.ShowMiniSparklines = value; SaveOptions(); } }
    }
    public bool InlinePace { get => Options.ShowInlinePaceBadges; set { if (CanExplore && value != InlinePace) { Options.ShowInlinePaceBadges = value; SaveOptions(); } } }
    public bool GlanceStrip { get => Options.ShowGlanceStrip; set { if (CanExplore && value != GlanceStrip) { Options.ShowGlanceStrip = value; SaveOptions(); } } }
    public bool Ghost { get => CanExplore && Options.GhostModeEnabled; set { if (CanExplore && value != Ghost) { Options.GhostModeEnabled = value; SaveOptions(); } } }
    public string MuteStatus => Options.AlertsMuted(Now) ? (Options.AlertsMutedUntilRestart ? "Muted until restart" :
        $"Muted until {Options.AlertsMutedUntilUtc?.ToLocalTime():t}") : "Alerts active";
    public IReadOnlyList<ProviderThresholdOption> ProviderThresholds { get; }
    public string? ActivityStatus => IsSample ? null : _activityStore?.Status;
    internal int ThresholdFor(string id) => Options.EffectiveThreshold(id, CanExplore);
    internal int ChartThreshold => SelectedSeries is { } series ? ThresholdFor(ProviderId(HistoryCatalog.GetProvider(series.Key.Window))) : Threshold;
    private static string ProviderId(HistoryProvider provider) => provider switch
    {
        HistoryProvider.Codex => "codex", HistoryProvider.Antigravity => "antigravity", HistoryProvider.Claude => "claude-code",
        HistoryProvider.Grok => "grok-build", _ => "github-copilot"
    };
    internal void RefreshMuteStatus() => OnPropertyChanged(nameof(MuteStatus));
    internal void RefreshControls() => Notify();
    internal void SetMute(AlertMute mute)
    {
        Options.SetMute(mute, Now);
        if (!IsSample) _manager.Save(_settings);
        Rebuild();
    }

    internal void SetLiveMute(AlertMute mute)
    {
        _settings.SetMute(mute, DateTimeOffset.UtcNow);
        _manager.Save(_settings);
        Rebuild();
    }

    internal void ToggleLiveGhost()
    {
        if (!IsPro || !_widget.IsFloatingMode) return;
        _settings.GhostModeEnabled = !_settings.GhostModeEnabled;
        PersistLiveOptions();
        Rebuild();
    }

    internal void TestAlert()
    {
        if (IsSample) AddActivity(_sampleActivity, Now, "Sample test alert");
        else TestAlertRequested?.Invoke();
    }

    internal string Summary(bool live = false)
    {
        var sample = IsSample && !live;
        var time = sample ? Now : DateTimeOffset.Now;
        var pace = sample ? _samplePace : _livePace;
        var visibleReadings = sample ? Readings : _live.Select(reading => new QuotaReading(reading.Snapshot with
        {
            Windows = reading.Snapshot.Windows.Where(w => _settings.IsQuotaWindowVisible(reading.Snapshot.ProviderId, w.Id)).ToArray()
        }, reading.IsStale));
        return QuotaSummaryFormatter.Format(visibleReadings, time,
            IsPro || sample ? (p, w) => pace.GetMetrics(p, w, time).EstimatedDepletion : null);
    }

    internal void ClearActivity()
    {
        if (!CanExplore) return;
        if (!IsSample) _activityStore?.Clear();
        Activity.Clear();
        Notify();
    }

    private QuotaHistory? _liveHistory;
    private BurnRateEstimator _livePace = new();
    private QuotaHistory _sampleHistory = new(null);
    private BurnRateEstimator _samplePace = new();
    private QuotaNotificationEvaluator _sampleAlerts = new();
    private AppSettings _previewSettings = new();
    private readonly ObservableCollection<string> _liveActivity = [];
    private readonly ObservableCollection<string> _sampleActivity = [];
    private int _frame;
    private bool _sample;
    private readonly SessionTracker _liveSession = new();
    // Demo steps are deterministic rotations through a known synthetic workday.
    // A real provider must still observe short enough intervals to infer usage.
    private readonly SessionTracker _sampleSession = new(TimeSpan.FromMinutes(60));
    private SessionTracker Session => IsSample ? _sampleSession : _liveSession;
    private TimelineHorizon _timelineHorizon = TimelineHorizon.Hours24;
    public TimelineHorizon TimelineHorizon
    {
        get => _timelineHorizon;
        set { if (SetProperty(ref _timelineHorizon, value)) RefreshSessionAndTimeline(); }
    }
    public DateTimeOffset TimelineNow { get; private set; }
    public IReadOnlyList<ResetTimelineMarker> TimelineMarkers { get; private set; } = [];
    private IReadOnlyList<SessionDisplayRow> _finishedLiveSession = [];
    private IReadOnlyList<SessionDisplayRow> _finishedSampleSession = [];
    private IReadOnlyList<SessionDisplayRow> FinishedSession
    {
        get => IsSample ? _finishedSampleSession : _finishedLiveSession;
        set { if (IsSample) _finishedSampleSession = value; else _finishedLiveSession = value; }
    }

    public bool SessionActive => Session.IsActive;
    public bool SessionIdle => !Session.IsActive;
    public string SessionElapsed => Session.StartedAt is { } start
        ? $"Session active · {CountdownFormatter.FormatDuration(Now - start)}" : SessionRows.Count > 0 ? "Last session (this app launch)" : "";
    public IReadOnlyList<SessionDisplayRow> SessionRows { get; private set; } = [];
    public bool ShowEmptySession => SessionActive && SessionRows.Count == 0;

    internal void StartOrResetSession()
    {
        FinishedSession = [];
        Session.Reset(Readings, Now);
        RefreshSessionAndTimeline();
    }

    internal void EndSession()
    {
        if (!Session.IsActive) return;
        RefreshSessionAndTimeline();
        FinishedSession = SessionRows;
        Session.Stop();
        RefreshSessionAndTimeline();
    }

    internal void RefreshSessionAndTimeline()
    {
        var now = Now;
        TimelineNow = now;
        var readings = Readings;
        TimelineMarkers = CanExplore ? ResetTimelineBuilder.Build(readings, now, TimelineHorizon) : [];
        SessionRows = SessionActive ? Session.ComputeDeltas(readings, now).Select(delta =>
        {
            var window = readings.First(r => r.Snapshot.ProviderId == delta.ProviderId)
                .Snapshot.Windows.First(w => w.Id == delta.WindowId);
            return new SessionDisplayRow(delta, WindowPaceEvaluator.Evaluate(window, now));
        }).ToArray() : FinishedSession;
        _widget.LiveSessionActive = IsPro && _liveSession.IsActive;
        foreach (var property in new[] { nameof(TimelineNow), nameof(TimelineMarkers), nameof(SessionActive),
                     nameof(SessionIdle), nameof(SessionElapsed), nameof(SessionRows), nameof(ShowEmptySession) })
            OnPropertyChanged(property);
    }
    private bool _constrained;
    private int _rangeDays = 7;
    private int _sampleRangeDays = 1;
    private ResetAgendaItem? _selected;
    private HistorySeries? _series;
    private IReadOnlyList<HistorySeries> _otherSeries = [];
    private IReadOnlyList<QuotaReading> _live = [];
    private ResetAgenda _agenda = new([], []);
    private bool _busy;
    private bool _updatingSelections;
    private string _storeMessage = "";

    internal WorkspaceViewModel(WidgetViewModel widget, AppSettings settings, SettingsManager manager,
        IProEntitlementService entitlement)
    {
        _widget = widget;
        _widget.StartLiveSessionRequested = () =>
        {
            if (!IsPro) return;
            _liveSession.Reset(_live, DateTimeOffset.Now);
            RefreshSessionAndTimeline();
        };
        _settings = settings;
        _manager = manager;
        Entitlement = entitlement;
        _historyPath = manager.HistoryFilePath;
        ProviderThresholds = ProviderCatalog.All.Select(d => new ProviderThresholdOption(d.ShortDisplayName,
            () => Options.ProviderLowQuotaThresholds.GetValueOrDefault(d.Id), threshold =>
            {
                if (!CanExplore) return;
                if (threshold == 0) Options.ProviderLowQuotaThresholds.Remove(d.Id);
                else if (Thresholds.Contains(threshold)) Options.ProviderLowQuotaThresholds[d.Id] = threshold;
                else return;
                SaveOptions();
            })).ToArray();
        _widget.QuotaStateUpdated += UpdateLive;
        _widget.VisibilityStateUpdated += UpdateLive;
        _widget.ProviderDiscoveryUpdated += UpdateLive;
        Entitlement.EntitlementChanged += EntitlementChanged;
        EntitlementChanged(entitlement.Status);
    }

    public bool IsPro => Entitlement.IsPro;
    public bool IsSample => _sample;
    public bool CanExplore => IsPro || IsSample;
    public bool CanExport => IsPro && !IsSample && Series.Count > 0;
    public bool CanClear => CanExplore && History?.CanClear == true;
    public bool CanPurchase => !IsSample && !Busy && !IsPro && Entitlement.ProductInfo.IsStoreAvailable;
    public bool CanRestore => !IsSample && !Busy && Entitlement is StoreProEntitlementService && Entitlement.ProductInfo.StoreId.Length > 0;
    public bool Busy { get => _busy; private set { SetProperty(ref _busy, value); Notify(); } }
    public bool DevOverride => IsPro && Entitlement is UnpackagedProEntitlementService;
    public string Banner => DevOverride ? "Pro (Dev Override)" : IsPro ? "AIQuotaBar Pro · Active" : "Free Edition";
    public string SampleBanner => IsPro ? "SAMPLE PREVIEW · Showing demo workday data" :
        "SAMPLE PREVIEW · Showing demo workday data - Unlock Pro to use with your live quotas";
    public string AdvanceLabel => _frame == SampleWorkday.LastFrame ? "Replay workday" : "Next reading";
    public string Price => Entitlement.ProductInfo.DisplayPrice;
    public string StoreMessage => _storeMessage.Length > 0 ? _storeMessage :
        Entitlement is UnpackagedProEntitlementService ? "The one-time upgrade is available in the Microsoft Store edition." :
        Entitlement.ProductInfo.StoreId.Length == 0 ? "Pro purchases are not available in this build." :
        Entitlement.Status == ProEntitlementStatus.Unknown ? "Windows could not verify the purchase. Try restoring when the Store is available." :
        IsPro ? "Your Pro purchase is active." : !CanPurchase ? "Store pricing is currently unavailable." : "";
    internal DateTimeOffset Now => IsSample ? SampleWorkday.Time(_frame) : DateTimeOffset.Now;
    private IReadOnlyList<QuotaReading> Readings => IsSample ? SampleWorkday.Read(_frame) : _live;
    private QuotaHistory? History => IsSample ? _sampleHistory : _liveHistory;
    private BurnRateEstimator Pace => IsSample ? _samplePace : _livePace;
    private AppSettings Options => IsSample ? _previewSettings : _settings;
    public IReadOnlyList<int> Thresholds { get; } = [5, 10, 15, 20, 30];
    public IReadOnlyList<RefreshCadencePreset> Presets { get; } = Enum.GetValues<RefreshCadencePreset>();
    public int Threshold { get => CanExplore ? Options.LowQuotaThresholdPercent : 10; set { if (CanExplore && Thresholds.Contains(value) && value != Threshold) { Options.LowQuotaThresholdPercent = value; SaveOptions(); } } }
    public bool LowAlerts { get => Options.LowQuotaNotificationsEnabled; set { if (CanExplore && LowAlerts != value) { Options.LowQuotaNotificationsEnabled = value; SaveOptions(); } } }
    public bool Recovery { get => Options.RecoveryNotificationsEnabled; set { if (CanExplore && Recovery != value) { Options.RecoveryNotificationsEnabled = value; SaveOptions(); } } }
    public bool ResetExpiryAlerts
    {
        get => Options.WarnBeforeBankedResetExpires;
        set { if (CanExplore && value != ResetExpiryAlerts) { Options.WarnBeforeBankedResetExpires = value; SaveOptions(); } }
    }
    public bool SurplusAlerts { get => Options.SurplusReminderEnabled; set { if (CanExplore && SurplusAlerts != value) { Options.SurplusReminderEnabled = value; SaveOptions(); } } }
    public double IdleOpacity { get => Options.UnfocusedWidgetOpacity; set { if (CanExplore && double.IsFinite(value) && IdleOpacity != value) { Options.UnfocusedWidgetOpacity = Math.Clamp(value, .6, 1); SaveOptions(); } } }
    public RefreshCadencePreset Cadence { get => Options.RefreshCadencePreset; set { if (CanExplore && Cadence != value) { Options.RefreshCadencePreset = value; SaveOptions(); } } }

    public bool Constrained { get => _constrained; set { if (SetProperty(ref _constrained, value)) Rebuild(); } }
    public int RangeDays
    {
        get => IsSample ? _sampleRangeDays : _rangeDays;
        set
        {
            if (value == RangeDays || value is not (1 or 7 or 30)) return;
            if (IsSample) _sampleRangeDays = value; else _rangeDays = value;
            Rebuild();
        }
    }
    public TimeSpan Range => TimeSpan.FromDays(RangeDays);
    public string NextTime { get; private set; } = "";
    public string AgentReason { get; private set; } = "";
    public string? RecommendedProvider { get; private set; }
    public string NextReset { get; private set; } = "";
    public string Agent { get; private set; } = "";
    public string Surplus { get; private set; } = "";
    public IReadOnlyList<ResetAgendaItem> Schedule { get; private set; } = [];
    public ResetAgendaItem? Selected
    {
        get => _selected;
        set { if (!_updatingSelections && SetProperty(ref _selected, value))
            {
                OnPropertyChanged(nameof(Siblings));
                OnPropertyChanged(nameof(SiblingNote));
                OnPropertyChanged(nameof(ShowGrokDashboard));
            } }
    }
    public bool ShowGrokDashboard => Selected?.ProviderId == "grok-build";
    private static string RelationLabel(ComparedReset sibling) => sibling.Relation switch
    {
        ResetWindowRelation.Later => "resets later",
        ResetWindowRelation.Earlier => "resets earlier",
        ResetWindowRelation.Elapsed => "reset elapsed, awaiting reading",
        ResetWindowRelation.Unreported => "reset time unavailable",
        ResetWindowRelation.SelectedResetUnknown => sibling.Item.ResetLabel,
        _ => "resets at the same time"
    };

    public IReadOnlyList<HistorySeries> Series { get; private set; } = [];
    public HistorySeries? SelectedSeries
    {
        get => _series;
        set
        {
            if (_updatingSelections) return;
            var selected = value is null ? null : Series.FirstOrDefault(series => series.Key == value.Key);
            if (value is not null && selected is null) selected = Series.FirstOrDefault();
            if (ReferenceEquals(_series, selected)) return;

            _updatingSelections = true;
            try
            {
                _series = selected;
                _otherSeries = Series.Where(series => series.Key != _series?.Key).ToArray();
                _comparisonSeries = _otherSeries.FirstOrDefault(series => series.Key == _comparisonSeries?.Key)
                    ?? _otherSeries.FirstOrDefault();
                OnPropertyChanged(nameof(SelectedSeries));
                OnPropertyChanged(nameof(SelectedSeriesKey));
                OnPropertyChanged(nameof(OtherSeries));
                OnPropertyChanged(nameof(ComparisonSeries));
                OnPropertyChanged(nameof(ComparisonSeriesKey));
                OnPropertyChanged(nameof(Metrics));
            }
            finally { _updatingSelections = false; }
            ChartChanged?.Invoke();
        }
    }
    public IReadOnlyList<CommandMetric> Metrics
    {
        get
        {
            if (_series is not { Samples.Count: > 0 } series) return
                [new("Current", "-"), new("Burn rate", "-"), new("Period low / high", "-"), new("Resets logged", "-")];
            var points = series.Samples;
            var item = _agenda.Upcoming.Concat(_agenda.Unresolved).FirstOrDefault(r => SeriesMatches(r, series));
            var rate = item == null ? null : Pace.GetMetrics(item.ProviderId, item.Window.Id, Now).PercentPerHour;
            var resets = points.Zip(points.Skip(1), QuotaHistory.IsReset).Count(reset => reset);
            return [new("Current", $"{points[^1].Remaining:0}%"), new("Burn rate", rate is null ? "-" : $"{rate:0.#}%/hr"),
                new("Period low / high", $"{points.Min(s => s.Remaining):0}% / {points.Max(s => s.Remaining):0}%"),
                new("Resets logged", resets.ToString())];
        }
    }

    public IReadOnlyList<ScheduleRow> ScheduleRows { get; private set; } = [];
    public IReadOnlyList<string> Siblings => Selected == null ? [] : ResetComparison.Create(_agenda, Selected)
        .Select(s => $"{s.Item.Window.DisplayName} · {s.Item.Window.RemainingPercent:0}% · {RelationLabel(s)}").ToArray();
    public string SiblingNote => Siblings.Count == 0 ? "No other reported windows for this provider." : "";
    private IEnumerable<ProviderSnapshot> FreshSnapshots => Readings
        .Where(r => !r.IsStale && r.Snapshot.Status == ProviderStatus.Available).Select(r => r.Snapshot);
    public int ReadyCredits => FreshSnapshots.Sum(s => s.AvailableBankedResetCount(Now));
    public IReadOnlyList<BankedResetRow> Vault => !CanExplore ? [] : FreshSnapshots
        .SelectMany(s => s.BankedResets.Where(c => c.IsAvailable(Now))
            .Select(c => new BankedResetRow(s.ProviderId, s.ProviderDisplayName, c, Now)))
        .OrderBy(row => row.Credit.ExpiresAt ?? DateTimeOffset.MaxValue).ToArray();
    public bool ShowVault => CanExplore && ReadyCredits > 0;
    public string VaultSummary => ReadyCredits == 0 ? "None currently" :
        Vault.FirstOrDefault()?.Credit.ExpiresAt is { } expiry ? $"Next expires {expiry.ToLocalTime():ddd d MMM}" : "Expiry not reported";
    public string VaultDetailNote => ReadyCredits > Vault.Count ? "The provider has not supplied details for every reset." : "";

    public string SurplusSummary => Surplus.Length == 0 ? "" : $"Expiring surplus · {Surplus}";
    public string? StorageMessage => History?.StorageMessage;
    public ObservableCollection<string> Activity => IsSample ? _sampleActivity : _liveActivity;
    internal event Action? ChartChanged;

    private void SaveOptions()
    {
        if (!IsSample)
        {
            PersistLiveOptions();
            UpdateLive();
        }
        Rebuild();
    }

    private void PersistLiveOptions()
    {
        _manager.Save(_settings);
        _widget.ApplyPowerSettings(IsPro);
        LiveOptionsChanged?.Invoke();
    }

    private void EntitlementChanged(ProEntitlementStatus status)
    {
        _widget.ApplyPowerSettings(IsPro);
        if (IsPro)
        {
            _liveHistory ??= new QuotaHistory(_historyPath);
            if (_activityStore == null)
            {
                _activityStore = new ActivityLogStorage(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_historyPath)!, "activity.json"));
                foreach (var entry in _activityStore.Entries)
                    _liveActivity.Add($"{entry.TimestampUtc.ToLocalTime():g} · {entry.Message}");
            }
        }
        else
        {
            _activityStore = null;
            _liveHistory = null;
            _livePace = new();
            _liveSession.Stop();
            _liveActivity.Clear();
        }
        LiveOptionsChanged?.Invoke();
        UpdateLive();
    }

    private void UpdateLive()
    {
        // Hidden providers still report account boundaries. Omit their rows while retaining
        // enough information to invalidate a previously visible account's history and pace.
        _live = _widget.Providers.Where(p => p.IsProviderDetected && p.LastSnapshot != null)
            .Select(p => new QuotaReading(p.IsVisibleByPreference ? p.LastSnapshot! : p.LastSnapshot! with { Windows = [], BankedResets = [], ReportedAvailableBankedResets = 0 },
                p.IsQuotaStale)).ToArray();
        if (IsPro)
        {
            _liveHistory!.Record(_live, DateTimeOffset.UtcNow);
            foreach (var reading in _live) _livePace.Observe(reading);
        }
        var now = DateTimeOffset.Now;
        var hints = ResetAgenda.Create(_live, now, true);
        var trends = IsPro && _settings.ShowMiniSparklines
            ? _liveHistory!.GetSeries(now, TimeSpan.FromHours(6)).Where(s => s.IsCurrentLaunch).ToDictionary(s => s.Key.WindowKey)
            : null;
        var items = hints.Upcoming.Concat(hints.Unresolved).ToLookup(i => (i.ProviderId, i.Window.Id));
        foreach (var provider in _widget.Providers)
        {
            foreach (var row in provider.AllWindows)
            {
                var item = items[(provider.ProviderId, row.Id)].FirstOrDefault();
                var metrics = IsPro && item != null ? _livePace.GetMetrics(provider.ProviderId, row.Id, now) : null;
                var surplus = IsPro && item != null && QuotaAdvisor.IsSurplus(item, _live, now, TimeSpan.FromHours(2),
                    _settings.LowQuotaThresholdPercent, id => _settings.EffectiveThreshold(id, true));
                var badge = _settings.ShowInlinePaceBadges && item != null ? PaceBadge(item, metrics, now, surplus) : null;
                var series = item != null && trends != null && _liveHistory!.FindWindow(provider.ProviderId, item.Window) is { } key
                    ? trends.GetValueOrDefault(key) : null;
                row.SetTrend(series?.Samples);
                row.SetInsight(IsPro && item != null ? Hint(item, _livePace, now, surplus) : null, badge, metrics);
            }
        }
        var best = IsPro ? QuotaAdvisor.BestAvailable(_live, now, _settings.LowQuotaThresholdPercent,
            id => _settings.EffectiveThreshold(id, true)) : null;
        _widget.Glance = best != null && _settings.ShowGlanceStrip ? GlanceLabel(best, _live, now) : "";
        if (!IsSample) Rebuild();
        else if (_liveSession.IsActive) _liveSession.ComputeDeltas(_live, DateTimeOffset.Now);
    }

    private static string FormatRoute(ResetAgendaItem route) => route.PoolName is { Length: > 0 } pool
        ? $"{route.ProviderName} ({pool})" : route.ProviderName;

    private static string GlanceLabel(ResetAgendaItem best, IReadOnlyList<QuotaReading> readings, DateTimeOffset now)
    {
        var reset = CountdownFormatter.FormatCountdown(best.Window.ResetsAt, now);
        var label = $"★ Available: {FormatRoute(best)} ({best.Window.DisplayName}: {best.Window.RemainingPercent:0}%{(reset == null ? "" : " · " + reset)})";
        var reserves = readings.Where(r => !r.IsStale && r.Snapshot.Status == ProviderStatus.Available)
            .Select(r => (Name: r.Snapshot.ProviderDisplayName, Count: r.Snapshot.AvailableBankedResetCount(now)))
            .Where(r => r.Count > 0).Select(r => $"{r.Name}: {r.Count} banked {(r.Count == 1 ? "reset" : "resets")}");
        return string.Join("  ·  ", reserves.Prepend(label));
    }

    private static string? PaceBadge(ResetAgendaItem item, BurnRateMetrics? metrics, DateTimeOffset now, bool surplus)
    {
        if (metrics?.PercentPerHour is not >= 1) return null;
        if (metrics.WillDepleteBeforeReset && metrics.EstimatedDepletion is { } eta)
            return $"~{CountdownFormatter.FormatDuration(eta)} left";
        if (item.Window.RemainingPercent >= 60 && surplus) return "Surplus";
        return $"−{metrics.PercentPerHour:0.#}%/hr" + (metrics.ProjectedRemainingAtReset.HasValue ? " · safe" : "");
    }

    private static string? Hint(ResetAgendaItem row, BurnRateEstimator pace, DateTimeOffset now, bool surplus)
    {
        var metrics = pace.GetMetrics(row.ProviderId, row.Window.Id, now);
        if (metrics.PercentPerHour is { } rate)
        {
            string projection = metrics.DepletionMarginBeforeReset is { } margin ? $"depletes ~{CountdownFormatter.FormatDuration(margin)} before reset" :
                metrics.ProjectedRemainingAtReset is { } spare ? $"On track · ~{spare:0}% spare at reset" :
                metrics.EstimatedDepletion is { } eta ? $"~{CountdownFormatter.FormatDuration(eta)} left" : "Reset time unavailable";
            return $"~{rate:0.#}%/hr · {projection}";
        }
        return surplus ? "Surplus before reset" : null;
    }

    internal void RecordActivity(QuotaNotificationType kind, bool muted)
    {
        if (!IsPro || _activityStore == null) return;
        _activityStore.Add(kind, muted, DateTimeOffset.UtcNow);
        var entry = _activityStore.Entries[0];
        AddActivity(_liveActivity, entry.TimestampUtc, entry.Message);
        OnPropertyChanged(nameof(ActivityStatus));
    }
    private static void AddActivity(ObservableCollection<string> list, DateTimeOffset time, string message)
    {
        list.Insert(0, $"{time.ToLocalTime():g} · {message}");
        if (list.Count > 100) list.RemoveAt(list.Count - 1);
    }

    internal void TrySample()
    {
        _finishedSampleSession = [];
        _sampleSession.Stop();
        _sample = true;
        _demoReserveWindowKey = null;
        _demoReservePercent = 20;
        _sampleRangeDays = 1;
        _frame = 0;
        _sampleHistory = new(null);
        _samplePace = new();
        _previewSettings = new();
        _sampleAlerts = new();
        _sampleActivity.Clear();
        _sampleAlerts.Activity += message => AddActivity(_sampleActivity, Now, message);
        for (; _frame <= SampleWorkday.OpeningFrame; _frame++) RecordSample();
        _frame = SampleWorkday.OpeningFrame;
        Rebuild();
    }

    private void RecordSample()
    {
        var readings = SampleWorkday.Read(_frame);
        _sampleHistory.Record(readings, Now);
        foreach (var reading in readings) _samplePace.Observe(reading);
        var rows = readings.SelectMany(r => r.Snapshot.Windows.Select(w => new QuotaObservation(r.Snapshot.ProviderId,
            r.Snapshot.ProviderDisplayName, w.Id, w.DisplayName, w.RemainingPercent, w.Status, Reset: w.ResetsAt, ObservedAt: Now, Pace: _samplePace.GetMetrics(r.Snapshot.ProviderId, w.Id, Now))));
        _sampleAlerts.ExpiringCredit(readings.Select(r => r.Snapshot), Now, Options);
        _sampleAlerts.Evaluate(rows, LowAlerts, Threshold, Recovery, SurplusAlerts, Now, providerThreshold: ThresholdFor,
            predictive: Predictive, muted: Options.AlertsMuted(Now), surplusEligible: obs =>
            {
                var snapshot = readings.FirstOrDefault(r => r.Snapshot.ProviderId == obs.ProviderId)?.Snapshot;
                var window = snapshot?.Windows.FirstOrDefault(w => w.Id == obs.WindowId);
                return snapshot is not null && window is not null &&
                    QuotaAdvisor.IsRouteUsable(new ResetAgendaItem(snapshot.ProviderId, snapshot.ProviderDisplayName, window),
                        readings, Now, Threshold, ThresholdFor);
            });
    }

    internal void Advance()
    {
        if (!IsSample) return;
        if (_frame >= SampleWorkday.LastFrame) { TrySample(); return; }
        _frame++;
        RecordSample();
        Rebuild();
    }
    internal void Live() { _sample = false; Rebuild(); }
    internal void ClearHistory() { if (CanExplore) History?.Clear(); Rebuild(); }
    internal string Export(bool json) => CanExport ? HistoryExporter.Export(History!.GetSeries(Now, Range), json) : "";
    internal void SelectProvider(string id) => Selected = Schedule.FirstOrDefault(r => r.ProviderId == id) ?? Selected;
    internal void SelectWindowHistory() => SelectedSeries = Selected == null ? null : Series.FirstOrDefault(s => SeriesMatches(Selected, s));

    private bool SeriesMatches(ResetAgendaItem r, HistorySeries s) =>
        s.IsCurrentLaunch && History?.FindWindow(r.ProviderId, r.Window) == s.Key.WindowKey;

    private void Rebuild()
    {
        var now = Now;
        RefreshSessionAndTimeline();
        _agenda = ResetAgenda.Create(Readings, now, true, Threshold, ThresholdFor);
        var freshReserveSources = Readings.Where(r => r.Snapshot.Timestamp <= now &&
            now - r.Snapshot.Timestamp <= TimeSpan.FromMinutes(10)).ToArray();
        var reserveAgenda = ResetAgenda.Create(freshReserveSources, now, includeHealthy: true);
        ReserveWindows = reserveAgenda.Upcoming.Concat(reserveAgenda.Unresolved)
            .Select(r => new ReserveWindowOption(WindowKey(r.ProviderId, r.Window.Id), r)).ToArray();
        if (ReserveWindowKey is null && ReserveWindows.FirstOrDefault() is { } first)
        {
            if (IsSample) _demoReserveWindowKey = first.Key; else _reserveWindowKey = first.Key;
        }
        RebuildReserveText(now);
        var next = _agenda.Upcoming.FirstOrDefault();
        NextReset = next?.SelectionLabel ?? "No upcoming reset";
        NextTime = next?.Window.ResetsAt is { } when
            ? $"{CountdownFormatter.FormatCountdown(when, now)} · {when.ToLocalTime():ddd HH:mm}" : "";
        var best = CanExplore ? QuotaAdvisor.BestAvailable(Readings, now, Threshold, ThresholdFor) : null;
        RecommendedProvider = best?.ProviderId;
        Agent = (best is null ? null : FormatRoute(best)) ?? "No verified route";
        AgentReason = best?.Reason ?? "No usable quota route could be verified.";
        Surplus = CanExplore ? string.Join(" • ", _agenda.Upcoming
            .Where(r => QuotaAdvisor.IsSurplus(r, Readings, now, TimeSpan.FromHours(2), Threshold, ThresholdFor))
            .Select(r => $"{r.SelectionLabel} ({r.Window.RemainingPercent:0}%)")) : "";
        Schedule = CanExplore ? _agenda.Upcoming.Concat(_agenda.Unresolved).Where(r => !Constrained || ResetAgenda.IsConstrained(r.Window, ThresholdFor(r.ProviderId))).ToArray() : [];
        ScheduleRows = Schedule.Select(item => new ScheduleRow(item,
            CountdownFormatter.FormatCountdown(item.Window.ResetsAt, now), PaceBadge(item, Pace.GetMetrics(item.ProviderId, item.Window.Id, now), now,
                QuotaAdvisor.IsSurplus(item, Readings, now, TimeSpan.FromHours(2), Threshold, ThresholdFor)),
            WindowPaceEvaluator.Evaluate(item.Window, now))).ToArray();
        _selected = Schedule.FirstOrDefault(r => r.ProviderId == _selected?.ProviderId && r.Window.Id == _selected.Window.Id) ?? Schedule.FirstOrDefault();
        Series = CanExplore ? History?.GetMergedSeries(now, Range) ?? [] : [];
        _series = Series.FirstOrDefault(s => s.Key == _series?.Key) ?? Series.FirstOrDefault();
        _otherSeries = Series.Where(s => s.Key != _series?.Key).ToArray();
        _comparisonSeries = _otherSeries.FirstOrDefault(s => s.Key == _comparisonSeries?.Key) ?? _otherSeries.FirstOrDefault();
        foreach (var option in ProviderThresholds) option.Refresh();
        // Replacing a WPF selector's ItemsSource briefly clears its SelectedItem.
        // Deliver collection changes before restoring the selection by its domain key.
        _updatingSelections = true;
        try { Notify(); }
        finally { _updatingSelections = false; }
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(ReserveWindowKey));
        OnPropertyChanged(nameof(SelectedSeries));
        OnPropertyChanged(nameof(SelectedSeriesKey));
        OnPropertyChanged(nameof(ComparisonSeries));
        OnPropertyChanged(nameof(ComparisonSeriesKey));
        ChartChanged?.Invoke();
    }
    private void Notify() => OnPropertyChanged(string.Empty);

    internal async Task StoreActionAsync(bool purchase, IntPtr owner)
    {
        if (purchase ? !CanPurchase : !CanRestore) return;
        Busy = true;
        try
        {
            if (purchase)
            {
                var result = await Entitlement.PurchaseProAsync(owner);
                _storeMessage = result switch
                {
                    ProPurchaseOutcome.Succeeded or ProPurchaseOutcome.AlreadyOwned => "AIQuotaBar Pro is active.",
                    ProPurchaseOutcome.Cancelled => "Purchase cancelled.",
                    _ => "The Store could not complete the purchase."
                };
            }
            else
            {
                var status = await Entitlement.RestorePurchaseAsync();
                _storeMessage = status switch
                {
                    ProEntitlementStatus.Pro => "AIQuotaBar Pro restored.",
                    ProEntitlementStatus.Free when Entitlement.ProductInfo.StoreId.Length > 0 => "No active Pro purchase found for this Store account.",
                    _ => ""
                };
            }
        }
        finally { Busy = false; }
    }

    internal async Task RefreshStoreAsync()
    {
        await Entitlement.RefreshEntitlementAsync();
        Notify();
    }

    public void Dispose()
    {
        _widget.StartLiveSessionRequested = null;
        _widget.QuotaStateUpdated -= UpdateLive;
        _widget.VisibilityStateUpdated -= UpdateLive;
        _widget.ProviderDiscoveryUpdated -= UpdateLive;
        Entitlement.EntitlementChanged -= EntitlementChanged;
    }
}

internal sealed record CommandMetric(string Label, string Value);
internal sealed record SessionDisplayRow(SessionDeltaRow Delta, WindowPaceResult WindowPace)
{
    public string Summary => $"{Delta.ProviderName} · {Delta.WindowName}: " +
        $"{-Delta.DeltaPercent:0.#} percentage points used (observed)" +
        (Delta.ResetOccurredDuringSession ? " • Reset during session" : "") +
        (Delta.HasObservationGap ? " • Tracking gap; total may be higher" : "") +
        (Delta.BurnPerHour is { } rate ? $" • {rate:0.#} points/hr" : "");
}

internal sealed record ScheduleRow(ResetAgendaItem Item, string? Countdown, string? Pace, WindowPaceResult WindowPace)
{
    public string ProviderId => Item.ProviderId;
    public double Remaining => Item.Window.RemainingPercent;
    public Health.QuotaHealthLevel Health => AIQuotaBar.App.Health.QuotaHealthHelper.GetHealthLevel(Remaining);
    public string Time => Countdown == null ? Item.ResetLabel : $"{Countdown} · {Item.ResetLabel}";
}

internal sealed class ProviderThresholdOption(string name, Func<int> read, Action<int> write) : ViewModelBase
{
    public string Name => name;
    public IReadOnlyList<string> Choices { get; } = ["Inherit", "5%", "10%", "15%", "20%", "30%"];
    public string Choice
    {
        get { int value = read(); return value > 0 ? $"{value}%" : "Inherit"; }
        set
        {
            if (Choice == value || !Choices.Contains(value)) return;
            write(value == "Inherit" ? 0 : int.Parse(value.TrimEnd('%')));
        }
    }
    internal void Refresh() => OnPropertyChanged(nameof(Choice));
}

internal sealed record ReserveWindowOption(string Key, ResetAgendaItem Item)
{
    public string Label => Item.SelectionLabel;
}
