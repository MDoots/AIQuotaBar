using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Analytics;

public sealed record BurnRateMetrics(
    double? PercentPerHour,
    TimeSpan? EstimatedDepletion,
    double? ProjectedRemainingAtReset,
    bool WillDepleteBeforeReset,
    TimeSpan? DepletionMarginBeforeReset);

/// <summary>Estimates quota consumption from a short, recent observation history.</summary>
public sealed class BurnRateEstimator
{
    private sealed record Sample(DateTimeOffset Timestamp, double Remaining, DateTimeOffset? Reset, string? Scope);

    private sealed class WindowHistory
    {
        public readonly List<Sample> Samples = [];
        public DateTimeOffset LastTouched;
    }

    private static readonly TimeSpan HistoryDuration = TimeSpan.FromMinutes(60);
    private const int MaxSamplesPerWindow = 256;
    private const int MaxTrackedWindows = 128;
    private readonly Dictionary<(string Provider, string Window), WindowHistory> _histories = [];

    public void Observe(QuotaReading reading)
    {
        var snapshot = reading.Snapshot;
        if (snapshot.Status == ProviderStatus.Cancelled) return;

        var known = snapshot.Windows.Where(QuotaReading.HasKnownQuota).ToArray();
        var providerKeys = _histories.Keys.Where(k => k.Provider == snapshot.ProviderId).ToArray();
        foreach (var key in providerKeys)
        {
            if (reading.IsStale || snapshot.Status != ProviderStatus.Available || known.All(w => w.Id != key.Window))
                _histories.Remove(key);
        }

        if (reading.IsStale || snapshot.Status != ProviderStatus.Available) return;

        foreach (var window in known)
        {
            var key = (snapshot.ProviderId, window.Id);
            if (!_histories.TryGetValue(key, out var history))
            {
                EnsureCapacity();
                _histories[key] = history = new WindowHistory();
            }

            var samples = history.Samples;
            var remaining = window.Status == QuotaWindowStatus.Exhausted ? 0 : window.RemainingPercent;
            if (samples.Count > 0)
            {
                var last = samples[^1];
                if (snapshot.Timestamp < last.Timestamp || last.Scope != snapshot.AccountScope ||
                    last.Reset != window.ResetsAt || remaining > last.Remaining + 0.5)
                    samples.Clear();
                else if (last.Timestamp == snapshot.Timestamp)
                    samples.RemoveAt(samples.Count - 1);
            }
            samples.Add(new(snapshot.Timestamp, remaining, window.ResetsAt, snapshot.AccountScope));

            history.LastTouched = snapshot.Timestamp;
            TrimHistory(samples, snapshot.Timestamp);
        }
    }

    /// <summary>Returns recent pace, depletion, and reset projections for one quota window.</summary>
    public BurnRateMetrics GetMetrics(string provider, string window, DateTimeOffset now)
    {
        var key = (provider, window);
        if (!_histories.TryGetValue(key, out var history) || history.Samples.Count == 0)
            return EmptyMetrics;

        var samples = history.Samples;
        // A caller's clock can move backwards independently of Observe. Invalidate the old epoch.
        if (now < samples[^1].Timestamp)
        {
            var latest = samples[^1];
            samples.Clear();
            samples.Add(latest);
            return EmptyMetrics;
        }

        TrimHistory(samples, now);
        if (samples.Count < 2) return EmptyMetrics;

        // Preserve the last idle point as the baseline, while discarding earlier idle time.
        var firstActive = 1;
        while (firstActive < samples.Count && samples[firstActive].Remaining >= samples[firstActive - 1].Remaining - 0.000001)
            firstActive++;
        var startIndex = firstActive == samples.Count ? samples.Count - 1 : firstActive - 1;
        var start = samples[startIndex];
        var end = samples[^1];
        var elapsed = end.Timestamp - start.Timestamp;
        var used = start.Remaining - end.Remaining;
        if (elapsed < TimeSpan.FromMinutes(3) || used <= 0)
            return EmptyMetrics;

        var pace = used / elapsed.TotalHours;
        if (!double.IsFinite(pace) || pace <= 0) return EmptyMetrics;

        var depletionSeconds = end.Remaining / pace * TimeSpan.FromHours(1).TotalSeconds;
        TimeSpan? depletion = double.IsFinite(depletionSeconds) && depletionSeconds >= 0 && depletionSeconds < TimeSpan.MaxValue.TotalSeconds
            ? TimeSpan.FromSeconds(depletionSeconds)
            : null;
        var resetAt = end.Reset;
        double? projected = null;
        var willDeplete = false;
        TimeSpan? margin = null;
        if (resetAt is { } reset && reset > now)
        {
            var untilReset = reset - now;
            projected = Math.Clamp(end.Remaining - pace * untilReset.TotalHours, 0, 100);
            willDeplete = depletion is { } estimate && estimate < untilReset;
            if (willDeplete && depletion is { } early)
                margin = untilReset - early;
        }

        return new(pace, depletion, projected, willDeplete, margin);
    }

    /// <summary>Only forecast a reserve from repeated recent consumption in the same window.</summary>
    public double? GetPlanningRate(string provider, string window, DateTimeOffset now)
    {
        if (!_histories.TryGetValue((provider, window), out var history)) return null;
        var recent = history.Samples.Where(s => s.Timestamp <= now && now - s.Timestamp <= TimeSpan.FromMinutes(45)).ToArray();
        if (recent.Length < 3 || now - recent[^1].Timestamp > TimeSpan.FromMinutes(5) ||
            recent[^1].Timestamp - recent[0].Timestamp < TimeSpan.FromMinutes(10)) return null;
        var drops = recent.Zip(recent.Skip(1), (a, b) => a.Remaining - b.Remaining).Count(delta => delta > .1);
        if (drops < 2 || recent[0].Remaining - recent[^1].Remaining < 2) return null;
        return GetMetrics(provider, window, now).PercentPerHour;
    }

    /// <summary>Backwards-compatible depletion estimate based on the latest observed timestamp.</summary>
    public TimeSpan? Estimate(string provider, string window)
    {
        if (!_histories.TryGetValue((provider, window), out var history) || history.Samples.Count == 0)
            return null;
        return GetMetrics(provider, window, history.Samples[^1].Timestamp).EstimatedDepletion;
    }

    private static readonly BurnRateMetrics EmptyMetrics = new(null, null, null, false, null);

    private static void TrimHistory(List<Sample> samples, DateTimeOffset now)
    {
        var cutoff = now.UtcTicks - HistoryDuration.Ticks;
        samples.RemoveAll(sample => sample.Timestamp.UtcTicks < cutoff);
        if (samples.Count > MaxSamplesPerWindow)
            samples.RemoveRange(0, samples.Count - MaxSamplesPerWindow);
    }

    private void EnsureCapacity()
    {
        if (_histories.Count < MaxTrackedWindows) return;
        var oldest = _histories.MinBy(pair => pair.Value.LastTouched).Key;
        _histories.Remove(oldest);
    }
}
