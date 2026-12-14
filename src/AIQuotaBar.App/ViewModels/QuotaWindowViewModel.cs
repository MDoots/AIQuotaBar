namespace AIQuotaBar.App.ViewModels;

using System.Windows;
using AIQuotaBar.App.Health;
using AIQuotaBar.App.Layout;
using AIQuotaBar.Core.Models;
using AIQuotaBar.Core.Utils;

public sealed class QuotaWindowViewModel : ViewModelBase
{
    private readonly QuotaWindow _model;
    private readonly string? _providerId;
    private WidgetLayoutMode _layoutMode = WidgetLayoutMode.Full;

    internal DateTimeOffset? ResetsAt => _model.ResetsAt;
    private string? _insight;
    internal AIQuotaBar.Core.Analytics.BurnRateMetrics? Pace { get; private set; }
    public System.Windows.Media.PointCollection? Trend { get; private set; }
    public bool ShowTrend => Trend != null && LayoutMode == WidgetLayoutMode.Full;
    public bool AtRisk => Pace?.WillDepleteBeforeReset == true;
    internal void SetTrend(IReadOnlyList<Pro.HistorySample>? samples)
    {
        System.Windows.Media.PointCollection? trend = null;
        if (samples is { Count: >= 2 })
        {
            int start = samples.Count - 1;
            while (start > 0 && !Pro.QuotaHistory.HasGap(samples[start - 1], samples[start])) start--;
            long span = samples[^1].UtcTicks - samples[start].UtcTicks;
            if (span > 0)
            {
                trend = new(samples.Count - start);
                for (int i = start; i < samples.Count; i++)
                    trend.Add(new((samples[i].UtcTicks - samples[start].UtcTicks) / (double)span, samples[i].Remaining / 100));
                trend.Freeze();
            }
        }
        Trend = trend;
        OnPropertyChanged(nameof(Trend));
        OnPropertyChanged(nameof(ShowTrend));
    }

    public string? Badge { get; private set; }
    public bool ShowBadge => Badge != null && LayoutMode == WidgetLayoutMode.Full;
    internal void SetInsight(string? insight, string? badge = null, AIQuotaBar.Core.Analytics.BurnRateMetrics? metrics = null)
    {
        Pace = metrics;
        OnPropertyChanged(nameof(AtRisk));
        if (Badge != badge)
        {
            Badge = badge;
            OnPropertyChanged(nameof(Badge));
            OnPropertyChanged(nameof(ShowBadge));
        }
        if (_insight == insight) return;
        _insight = insight;
        OnPropertyChanged(nameof(TooltipText));
    }

    public string Id => _model.Id;
    public string? ProviderId => _providerId;
    public string RawDisplayName => _model.DisplayName;
    public string DisplayName => QuotaLabelFormatter.Format(_model.DisplayName, _layoutMode, _providerId, _model.Id);
    internal bool HasKnownQuota => Core.Analytics.QuotaReading.HasKnownQuota(_model);
    public double RemainingPercent => _model.RemainingPercent;
    public QuotaHealthLevel HealthLevel => QuotaHealthHelper.GetHealthLevel(RemainingPercent);
    public double UsedPercent => _model.ClampedUsedPercent;
    public int DisplayRemainingPercent => (int)Math.Round(_model.RemainingPercent, MidpointRounding.AwayFromZero);
    public int DisplayUsedPercent => (int)Math.Round(_model.ClampedUsedPercent, MidpointRounding.AwayFromZero);
    public string OverviewRemainingText => HasKnownQuota ? $"{DisplayRemainingPercent}% left" : "Unavailable";
    public string OverviewResetText => ResetCountdown is { Length: > 0 } time
        ? ExactResetTime is null ? time : $"Reset: {time}"
        : "Reset not reported";
    public string RemainingText => $"{DisplayRemainingPercent}%";
    public string PercentText => $"{DisplayRemainingPercent}%";
    public string UsedText => $"{DisplayUsedPercent}% used";
    private bool ReadyOnFirstUse => _providerId == "antigravity" && _model.ResetsAt == null &&
        _model.Status == QuotaWindowStatus.Active && RemainingPercent >= 99.9;
    public string? ResetCountdown => ReadyOnFirstUse ? "Ready" : CountdownFormatter.FormatCountdown(_model.ResetsAt);
    public bool HasCountdown => !string.IsNullOrWhiteSpace(ResetCountdown);
    public bool ShowCountdown => _layoutMode is WidgetLayoutMode.Full or WidgetLayoutMode.Compact && HasCountdown;
    public Thickness RemainingMargin => ShowCountdown ? new Thickness(0, 0, 6, 0) : new Thickness(0);
    public string? ExactResetTime => _model.ResetsAt?.ToLocalTime().ToString("dddd, d MMMM, HH:mm");

    public WidgetLayoutMode LayoutMode
    {
        get => _layoutMode;
        set
        {
            if (_layoutMode != value)
            {
                _layoutMode = value;
                OnPropertyChanged(nameof(LayoutMode));
                OnPropertyChanged(nameof(ShowBadge));
                OnPropertyChanged(nameof(ShowTrend));
                OnPropertyChanged(nameof(DisplayName));
                OnPropertyChanged(nameof(ShowCountdown));
                OnPropertyChanged(nameof(RemainingMargin));
                OnPropertyChanged(nameof(WindowPadding));
                OnPropertyChanged(nameof(TooltipText));
            }
        }
    }

    public Thickness WindowPadding => _layoutMode == WidgetLayoutMode.Micro ? new Thickness(4, 4, 4, 4) : new Thickness(7, 5, 7, 5);

    public string FormattedRemainingPercent
    {
        get
        {
            var rounded1 = Math.Round(_model.RemainingPercent, 1, MidpointRounding.AwayFromZero);
            var rounded0 = Math.Round(_model.RemainingPercent, 0, MidpointRounding.AwayFromZero);
            return Math.Abs(rounded1 - rounded0) > 0.001
                ? rounded1.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                : rounded0.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
    
    public string TooltipText
    {
        get
        {
            var lines = new List<string>
            {
                $"{DisplayName}: {FormattedRemainingPercent}% quota remaining"
            };

            if (!string.IsNullOrWhiteSpace(ResetCountdown))
            {
                lines.Add(ReadyOnFirstUse ? "Full quota ready · reset timer starts on first use" : char.ToUpperInvariant(ResetCountdown[0]) + ResetCountdown[1..]);
            }

            if (!string.IsNullOrWhiteSpace(ExactResetTime))
            {
                lines.Add($"Reset: {ExactResetTime}");
            }

            if (_insight != null) lines.Add(_insight);
            return string.Join(Environment.NewLine, lines);
        }
    }

    public string AccessibilityText
    {
        get
        {
            var text = $"{DisplayName}, {DisplayRemainingPercent} percent remaining";
            if (!string.IsNullOrWhiteSpace(ResetCountdown))
            {
                text += $", {ResetCountdown}";
            }
            return text;
        }
    }

    public QuotaWindowStatus Status => _model.Status;
    public bool IsExhausted => _model.Status == QuotaWindowStatus.Exhausted;

    public IReadOnlyList<string> CandidateLabels { get; }

    public QuotaWindowViewModel(QuotaWindow model, string? providerId = null)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _providerId = providerId;
        CandidateLabels = QuotaLabelFormatter.GetCandidateLabels(_model.DisplayName, _providerId, _model.Id);
    }

    public void RefreshCountdown()
    {
        OnPropertyChanged(nameof(ResetCountdown));
        OnPropertyChanged(nameof(OverviewResetText));
        OnPropertyChanged(nameof(HasCountdown));
        OnPropertyChanged(nameof(ShowCountdown));
        OnPropertyChanged(nameof(RemainingMargin));
        OnPropertyChanged(nameof(AccessibilityText));
        OnPropertyChanged(nameof(ExactResetTime));
        OnPropertyChanged(nameof(TooltipText));
    }
}
