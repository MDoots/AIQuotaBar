using AIQuotaBar.Core.Analytics;
using System.Globalization;
using System.Text.Json.Serialization;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.App.Pro;

internal readonly record struct HistorySample(
    [property: JsonRequired] HistoryWindow Window,
    [property: JsonRequired] HistoryCadence Cadence,
    [property: JsonRequired] long Launch,
    [property: JsonRequired] long UtcTicks,
    [property: JsonRequired] double Remaining,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? OtherDurationMinutes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int LocalSlot = 0)
{
    [JsonIgnore]
    internal bool IsValid => Enum.IsDefined(Window) && Enum.IsDefined(Cadence) &&
        (Window is >= HistoryWindow.OtherCodex and <= HistoryWindow.OtherClaude ? LocalSlot is > 0 and <= QuotaHistory.MaximumSamples : LocalSlot == 0) &&
        ((Cadence == HistoryCadence.Unspecified && OtherDurationMinutes is null) ||
            HistoryCatalog.GetProvider(Window) == HistoryProvider.Codex) &&
        (OtherDurationMinutes is null || (Cadence == HistoryCadence.Unspecified &&
            OtherDurationMinutes > 0 && OtherDurationMinutes <= TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerMinute &&
            OtherDurationMinutes is not (300 or 10080 or 43200))) &&
        Launch is > 0 and < long.MaxValue && UtcTicks > 0 && UtcTicks <= DateTimeOffset.MaxValue.UtcTicks &&
        double.IsFinite(Remaining) && Remaining is >= 0 and <= 100;

    internal HistorySeriesKey SeriesKey => new(Window, Cadence, Launch, OtherDurationMinutes, LocalSlot);
}

internal readonly record struct HistorySeriesKey(
    HistoryWindow Window, HistoryCadence Cadence, long Launch, long? OtherDurationMinutes = null, int LocalSlot = 0)
{
    internal HistoryWindowKey WindowKey => new(Window, Cadence, OtherDurationMinutes, LocalSlot);
}

internal sealed record HistorySeries(HistorySeriesKey Key, IReadOnlyList<HistorySample> Samples, bool IsCurrentLaunch)
{
    internal string WindowLabel => HistoryCatalog.Label(Key.Window, Key.Cadence, Key.OtherDurationMinutes, Key.LocalSlot);
    public string Label => IsCurrentLaunch || Key.Launch == 0
        ? WindowLabel
        : $"{WindowLabel} (earlier launch, {FormatTime(Samples[0].UtcTicks, "d MMM HH:mm")})";

    public override string ToString() => Label;

    internal static string FormatTime(long utcTicks, string format) =>
        new DateTimeOffset(utcTicks, TimeSpan.Zero).ToLocalTime().ToString(format, CultureInfo.InvariantCulture);
}

internal sealed class QuotaHistory
{
    internal const int MaximumSamples = 65_536;
    private static readonly long RetentionTicks = TimeSpan.FromDays(30).Ticks;
    private static readonly long BucketTicks = TimeSpan.FromMinutes(15).Ticks;
    private readonly HistoryStorage? _storage;
    private readonly object _gate = new();
    private readonly Dictionary<SampleBucket, HistorySample> _samples = [];
    private readonly Dictionary<HistoryProvider, (long Timestamp, string? Scope, bool EqualTimeInvalidated)> _providerState = [];
    // Unknown provider-defined IDs can contain arbitrary text. Store only a per-launch ordinal.
    private readonly Dictionary<(HistoryProvider Provider, string Window), int> _localSlots = [];
    internal HistoryWindowKey? FindWindow(string id, QuotaWindow quota)
    {
        var known = HistoryCatalog.GetWindowKey(id, quota);
        if (known.HasValue || HistoryCatalog.GetProvider(id) is not { } provider) return known;
        return _localSlots.TryGetValue((provider, quota.Id), out var slot)
            ? new(HistoryCatalog.OtherWindow(provider), HistoryCadence.Unspecified, null, slot) : null;
    }

    private HistoryWindowKey? GetOrCreateWindow(string id, HistoryProvider provider, QuotaWindow quota)
    {
        var key = FindWindow(id, quota);
        if (key.HasValue || _localSlots.Count >= MaximumSamples) return key;
        int slot = _localSlots.Count + 1;
        _localSlots.Add((provider, quota.Id), slot);
        return new(HistoryCatalog.OtherWindow(provider), HistoryCadence.Unspecified, null, slot);
    }

    private readonly HashSet<HistoryProvider> _accountBoundariesBeforeRestore = [];
    private long _launch = 1;
    private HistoryLoadResult _loadResult = HistoryLoadResult.Loaded;
    private bool _storeChanged;
    private bool _dirty;
    private bool _clearFailed;

    internal QuotaHistory(string? storageFile)
    {
        if (storageFile is null)
        {
            return;
        }

        _storage = new HistoryStorage(storageFile);
        _loadResult = HistoryLoadResult.Unavailable;
        RestoreSavedSamples();
    }

    internal string? StorageMessage { get; private set; }

    internal bool CanClear => _samples.Count != 0 || StorageMessage is not null;

    internal void Record(IReadOnlyList<QuotaReading> observations, DateTimeOffset now)
    {
        lock (_gate)
        {
            RestoreSavedSamples();
            var cutoff = now.UtcTicks - RetentionTicks;
            foreach (var observation in observations)
            {
                var snapshot = observation.Snapshot;
                if (snapshot.Status == ProviderStatus.Cancelled ||
                    snapshot.Timestamp.UtcTicks <= 0 || snapshot.Timestamp.UtcTicks < cutoff || snapshot.Timestamp > now ||
                    HistoryCatalog.GetProvider(snapshot.ProviderId) is not { } provider)
                {
                    continue;
                }

                var timestamp = snapshot.Timestamp.UtcTicks;
                var previous = _providerState.GetValueOrDefault(provider);
                bool sameTime = timestamp == previous.Timestamp;
                if (timestamp < previous.Timestamp || (sameTime && previous.EqualTimeInvalidated))
                {
                    continue;
                }

                var scopeChanged = snapshot.AccountScope is not null &&
                    (previous.Scope is not null
                        ? !string.Equals(previous.Scope, snapshot.AccountScope, StringComparison.Ordinal)
                        : _samples.Values.Any(point => point.Launch == _launch && HistoryCatalog.GetProvider(point.Window) == provider));
                bool signedOut = snapshot.Status == ProviderStatus.Unauthenticated;
                bool invalidate = signedOut || scopeChanged;
                if ((sameTime || observation.IsStale) && !invalidate)
                {
                    continue;
                }

                if (invalidate)
                {
                    RemoveSamples(point => HistoryCatalog.GetProvider(point.Window) == provider);
                    if (_loadResult == HistoryLoadResult.Unavailable)
                        _accountBoundariesBeforeRestore.Add(provider);
                }

                // The normalized adapter may observe a new account before its quota request fails.
                var scope = signedOut ? null : snapshot.AccountScope ?? previous.Scope;
                _providerState[provider] = (timestamp, scope, sameTime);
                // Equal-time account evidence can invalidate readings. A strictly newer reading starts the new series.
                if (sameTime || observation.IsStale || snapshot.Status != ProviderStatus.Available)
                {
                    continue;
                }

                foreach (var quota in snapshot.Windows)
                {
                    if (QuotaReading.HasKnownQuota(quota) &&
                        GetOrCreateWindow(snapshot.ProviderId, provider, quota) is { } key)
                    {
                        double remaining = quota.Status == QuotaWindowStatus.Exhausted ? 0 : quota.RemainingPercent;
                        AddSample(new HistorySample(key.Window, key.Cadence, _launch, timestamp, remaining,
                            key.OtherDurationMinutes, key.LocalSlot));
                    }
                }
            }

            Expire(now.UtcTicks);
            SaveChanges();
        }
    }

    internal void Clear()
    {
        lock (_gate)
        {
            _samples.Clear();
            // Keep the in-process watermark so a stale replay cannot recreate cleared samples.
            _dirty = false;
            _clearFailed = _storage?.TryClear() == false;
            if (!_clearFailed)
            {
                _loadResult = HistoryLoadResult.Loaded;
                _storeChanged = false;
                _accountBoundariesBeforeRestore.Clear();
            }

            StorageMessage = _clearFailed ? "History was cleared on screen. Some saved files could not be deleted. Try again." : null;
        }
    }

    internal IReadOnlyList<HistorySeries> GetSeries(DateTimeOffset now, TimeSpan range)
    {
        lock (_gate)
        {
            var utcNow = now.UtcTicks;
            var cutoff = utcNow - range.Ticks;
            Expire(utcNow);
            if (_dirty)
            {
                SaveChanges();
            }

            return _samples.Values
                .Where(point => point.UtcTicks >= cutoff && point.UtcTicks <= utcNow)
                .GroupBy(point => point.SeriesKey)
                .OrderByDescending(group => group.Key.Launch)
                .ThenBy(group => group.Key.Window)
                .ThenBy(group => group.Key.Cadence)
                .ThenBy(group => group.Key.OtherDurationMinutes)
                .Select(group => new HistorySeries(group.Key, group.OrderBy(point => point.UtcTicks).ToArray(), group.Key.Launch == _launch))
                .ToArray();
        }
    }

    internal IReadOnlyList<HistorySeries> GetMergedSeries(DateTimeOffset now, TimeSpan range)
    {
        // Additional slots are anonymous ordinals allocated independently by each process.
        // Only named windows have a stable meaning across launches.
        return GetSeries(now, range)
            .GroupBy(s => s.Key.LocalSlot == 0 ? s.Key with { Launch = 0 } : s.Key)
            .Select(g => new HistorySeries(g.Key, g.SelectMany(s => s.Samples).OrderBy(s => s.UtcTicks).ToArray(),
                g.Any(s => s.IsCurrentLaunch)))
            .OrderBy(s => s.Key.Window).ThenBy(s => s.Key.Cadence).ThenBy(s => s.Key.LocalSlot)
            .ToArray();
    }

    internal static bool HasGap(HistorySample previous, HistorySample next) =>
        previous.Launch != next.Launch || next.UtcTicks - previous.UtcTicks > TimeSpan.FromMinutes(45).Ticks;

    internal static bool IsReset(HistorySample previous, HistorySample next) =>
        !HasGap(previous, next) &&
        previous.Window == next.Window && previous.Cadence == next.Cadence &&
        previous.OtherDurationMinutes == next.OtherDurationMinutes && previous.LocalSlot == next.LocalSlot &&
        next.UtcTicks > previous.UtcTicks && (next.Remaining - previous.Remaining >= 25 ||
            (next.Remaining == 100 && previous.Remaining < 100));


    private void RestoreSavedSamples()
    {
        if (_loadResult != HistoryLoadResult.Unavailable || _clearFailed || _storage is null)
            return;

        _loadResult = _storage.Load(out var loaded);
        if (_loadResult != HistoryLoadResult.Loaded)
        {
            StorageMessage = _loadResult == HistoryLoadResult.InvalidContent
                ? "Saved history is damaged or uses an unsupported format. New readings are kept in memory for this session."
                : "Saved history could not be read. New readings are held in memory while storage is unavailable.";
            return;
        }

        // A workspace can already have readings if storage was blocked at startup.
        // Give them a separate launch and respect any account changes observed in the meantime.
        var current = _samples.Values.ToArray();
        _samples.Clear();
        // Launch values identify and order groups locally. Rebase saturated ordinals to leave room for this launch.
        var rebasedLaunches = loaded.Any(sample => sample.Launch == long.MaxValue - 1)
            ? loaded.Select(sample => sample.Launch).Distinct().Order()
                .Select((previous, index) => (Previous: previous, Current: (long)index + 1))
                .ToDictionary(launch => launch.Previous, launch => launch.Current)
            : null;
        bool removedOldAccount = false;
        foreach (var sample in loaded)
        {
            long launch = rebasedLaunches is null ? sample.Launch : rebasedLaunches[sample.Launch];
            _launch = Math.Max(_launch, launch + 1);
            if (_accountBoundariesBeforeRestore.Contains(HistoryCatalog.GetProvider(sample.Window)))
                removedOldAccount = true;
            else
                AddSample(sample with { Launch = launch });
        }

        _dirty = removedOldAccount || rebasedLaunches is not null;
        foreach (var sample in current)
            AddSample(sample with { Launch = _launch });

        _accountBoundariesBeforeRestore.Clear();
        StorageMessage = null;
    }

    private void AddSample(HistorySample point)
    {
        var bucket = new SampleBucket(point.SeriesKey, point.UtcTicks / BucketTicks);
        if (!_samples.TryGetValue(bucket, out var existing) || existing.UtcTicks < point.UtcTicks)
        {
            _samples[bucket] = point;
            _dirty = true;
        }
    }

    private void Expire(long now)
    {
        RemoveSamples(point => point.UtcTicks < now - RetentionTicks);
        if (_samples.Count > MaximumSamples)
        {
            // A clock rollback can put saved readings ahead of the current clock. Keep them
            // when there is room, but prefer observations that are visible in the current range.
            var future = _samples.Where(pair => pair.Value.UtcTicks > now).OrderByDescending(pair => pair.Value.UtcTicks);
            var visible = _samples.Where(pair => pair.Value.UtcTicks <= now).OrderBy(pair => pair.Value.UtcTicks);
            var excess = future.Concat(visible).Take(_samples.Count - MaximumSamples).ToArray();
            foreach (var pair in excess)
            {
                _samples.Remove(pair.Key);
            }

            _dirty = true;
        }
    }

    private void RemoveSamples(Func<HistorySample, bool> predicate)
    {
        foreach (var pair in _samples)
        {
            if (predicate(pair.Value))
            {
                _samples.Remove(pair.Key);
                _dirty = true;
            }
        }
    }

    private void SaveChanges()
    {
        if (!_dirty || _loadResult != HistoryLoadResult.Loaded || _storeChanged || _clearFailed)
        {
            return;
        }

        if (_storage is null)
        {
            _dirty = false;
            return;
        }

        var chronological = _samples.Values.OrderBy(point => point.UtcTicks).ToArray();
        var result = _storage.Save(chronological);
        if (result == HistorySaveResult.Saved)
        {
            _dirty = false;
            StorageMessage = null;
        }
        else if (result == HistorySaveResult.Changed)
        {
            _storeChanged = true;
            StorageMessage = "Saved history changed outside this session. New readings are kept in memory until restart.";
        }
        else
        {
            StorageMessage ??= "History could not be saved. New observations are available for this launch.";
        }
    }

    private readonly record struct SampleBucket(HistorySeriesKey Series, long Bucket);
}
