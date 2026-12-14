using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Analytics;

/// <summary>Tracks observed percentage-point drops between comparable session readings.</summary>
public sealed class SessionTracker(TimeSpan? maximumObservationGap = null)
{
    private readonly TimeSpan _maximumObservationGap = maximumObservationGap ?? TimeSpan.FromMinutes(10);
    private sealed class TrackedWindow(ProviderSnapshot snapshot, QuotaWindow window)
    {
        public string? Scope { get; } = snapshot.AccountScope;
        public DateTimeOffset Timestamp { get; set; } = snapshot.Timestamp;
        public DateTimeOffset? Reset { get; set; } = window.ResetsAt;
        public double Remaining { get; set; } = window.RemainingPercent;
        public double Used { get; set; }
        public TimeSpan ObservedTime { get; set; }
        public bool HadReset { get; set; }
        public bool Gap { get; set; }
        public bool Missing { get; set; }
    }

    private readonly Dictionary<(string ProviderId, string WindowId), TrackedWindow> _windows = [];
    public DateTimeOffset? StartedAt { get; private set; }
    public bool IsActive => StartedAt.HasValue;

    public void Start(IEnumerable<QuotaReading> readings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(readings);
        _windows.Clear();
        StartedAt = now;
        _ = ComputeDeltas(readings, now);
    }

    public void Stop()
    {
        StartedAt = null;
        _windows.Clear();
    }

    public void Reset(IEnumerable<QuotaReading> readings, DateTimeOffset now) => Start(readings, now);

    public IReadOnlyList<SessionDeltaRow> ComputeDeltas(IEnumerable<QuotaReading> current, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (StartedAt is not { } start) return [];
        var seen = new HashSet<(string, string)>();
        var rows = new List<SessionDeltaRow>();
        foreach (var reading in current)
        {
            var snapshot = reading.Snapshot;
            if (reading.IsStale || snapshot.Status != ProviderStatus.Available || snapshot.Timestamp > now) continue;
            foreach (var window in snapshot.Windows.Where(QuotaReading.HasKnownQuota))
            {
                var key = (snapshot.ProviderId, window.Id);
                if (!seen.Add(key)) continue;
                if (!_windows.TryGetValue(key, out var track) ||
                    !string.Equals(track.Scope, snapshot.AccountScope, StringComparison.Ordinal))
                {
                    if (track != null && snapshot.Timestamp <= track.Timestamp) continue;
                    var gap = track != null || snapshot.Timestamp > start;
                    _windows[key] = track = new(snapshot, window) { Gap = gap };
                }
                else if (snapshot.Timestamp > track.Timestamp)
                {
                    var elapsed = snapshot.Timestamp - track.Timestamp;
                    var crossedReset = track.Reset is { } reset && reset <= snapshot.Timestamp;
                    var changedReset = track.Reset.HasValue && window.ResetsAt.HasValue && track.Reset != window.ResetsAt;
                    var comparable = !track.Missing && elapsed <= _maximumObservationGap &&
                        !crossedReset && !changedReset && track.Reset == window.ResetsAt &&
                        window.RemainingPercent <= track.Remaining;
                    if (comparable)
                    {
                        track.Used += track.Remaining - window.RemainingPercent;
                        track.ObservedTime += snapshot.Timestamp - (track.Timestamp < start ? start : track.Timestamp);
                    }
                    else track.Gap = true;
                    track.HadReset |= crossedReset && (changedReset || window.RemainingPercent > track.Remaining);
                    track.Timestamp = snapshot.Timestamp;
                    track.Reset = window.ResetsAt;
                    track.Remaining = window.RemainingPercent;
                    track.Missing = false;
                }

                if (track.Missing) continue;
                double? rate = !track.Gap && track.Used > 0 && track.ObservedTime >= TimeSpan.FromMinutes(3)
                    ? track.Used / track.ObservedTime.TotalHours : null;
                rows.Add(new(key.ProviderId, snapshot.ProviderDisplayName, key.Id, window.DisplayName,
                    -track.Used, rate, track.HadReset) { HasObservationGap = track.Gap });
            }
        }

        foreach (var (key, track) in _windows)
            if (!seen.Contains(key)) { track.Missing = true; track.Gap = true; }

        return rows.OrderBy(row => row.ProviderId, StringComparer.Ordinal).ThenBy(row => row.WindowId, StringComparer.Ordinal).ToArray();
    }
}
