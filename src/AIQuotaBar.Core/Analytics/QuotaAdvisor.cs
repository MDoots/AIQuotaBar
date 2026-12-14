namespace AIQuotaBar.Core.Analytics;

public static class QuotaAdvisor
{
    internal static string Pool(string provider, string id) =>
        provider == "antigravity" && id.StartsWith("gemini_", StringComparison.Ordinal) ? "Gemini" :
        provider == "antigravity" && id.StartsWith("claude_and_gpt_", StringComparison.Ordinal) ? "Claude & GPT" : "";

    private static bool IsUsable(Models.QuotaWindow window, DateTimeOffset now, int threshold) =>
        QuotaReading.HasKnownQuota(window) && !ResetAgenda.IsConstrained(window, threshold) &&
        window.RemainingPercent > 0 && !(window.ResetsAt <= now);

    private static IEnumerable<Models.QuotaWindow> Caps(Models.ProviderSnapshot snapshot, string pool) =>
        snapshot.Windows.Where(w => Pool(snapshot.ProviderId, w.Id) is var key && (key == "" || key == pool));

    public static ResetAgendaItem? BestAvailable(IEnumerable<QuotaReading> readings, DateTimeOffset now, int threshold,
        Func<string, int>? providerThreshold = null)
    {
        // Percentages from different plans are not interchangeable. Prefer a verified,
        // earlier renewal; without consumption samples this is not a runway estimate.
        return readings.Where(r => !r.IsStale && r.Snapshot.Status == Models.ProviderStatus.Available)
            .SelectMany(r => Options(r.Snapshot, now, providerThreshold?.Invoke(r.Snapshot.ProviderId) ?? threshold))
            .OrderBy(item => item.Renewal ?? DateTimeOffset.MaxValue)
            .ThenBy(item => item.Item.ProviderId, StringComparer.Ordinal)
            .ThenBy(item => item.Item.PoolName, StringComparer.Ordinal)
            .Select(item => item.Item).FirstOrDefault();
    }

    private static IEnumerable<(ResetAgendaItem Item, DateTimeOffset? Renewal)> Options(Models.ProviderSnapshot snapshot,
        DateTimeOffset now, int threshold)
    {
        var groups = snapshot.Windows.Select(w => Pool(snapshot.ProviderId, w.Id)).Distinct().ToArray();
        foreach (var pool in groups.Where(p => p != "" || groups.Length == 1))
        {
            var caps = Caps(snapshot, pool).ToArray();
            if (caps.Length == 0 || !caps.All(w => IsUsable(w, now, threshold))) continue;
            var limiting = caps.MinBy(w => w.RemainingPercent)!;
            var renewing = caps.Where(w => w.ResetsAt > now).MinBy(w => w.ResetsAt);
            var reason = $"{limiting.DisplayName} is lowest at {limiting.RemainingPercent:0}% remaining. " +
                (renewing?.ResetsAt is { } reset
                    ? $"Next verified reset: {renewing.DisplayName}, {reset.ToLocalTime():ddd HH:mm}."
                    : "No verified reset time.");
            yield return (new ResetAgendaItem(snapshot.ProviderId, snapshot.ProviderDisplayName, limiting)
            {
                AccountScope = snapshot.AccountScope, PoolName = pool == "" ? null : pool, Reason = reason
            }, renewing?.ResetsAt);
        }
    }

    public static bool IsSurplus(ResetAgendaItem item, DateTimeOffset now, TimeSpan horizon) =>
        item.Window.Status == Models.QuotaWindowStatus.Active && item.Window.RemainingPercent >= 40 &&
        item.Window.ResetsAt is { } reset && reset > now && reset - now < horizon;

    public static bool IsSurplus(ResetAgendaItem item, IEnumerable<QuotaReading> readings, DateTimeOffset now,
        TimeSpan horizon, int threshold, Func<string, int>? providerThreshold = null)
        => IsSurplus(item, now, horizon) && IsRouteUsable(item, readings, now, threshold, providerThreshold);

    public static bool IsRouteUsable(ResetAgendaItem item, IEnumerable<QuotaReading> readings, DateTimeOffset now,
        int threshold, Func<string, int>? providerThreshold = null)
    {
        var reading = readings.FirstOrDefault(r => r.Snapshot.ProviderId == item.ProviderId);
        if (reading is not { IsStale: false } || reading.Snapshot.Status != Models.ProviderStatus.Available) return false;
        var effective = providerThreshold?.Invoke(item.ProviderId) ?? threshold;
        var pool = Pool(item.ProviderId, item.Window.Id);
        return reading.Snapshot.Windows.Any(w => w.Id == item.Window.Id) && Caps(reading.Snapshot, pool).All(w => IsUsable(w, now, effective)) &&
            (pool != "" || reading.Snapshot.Windows.All(w => Pool(item.ProviderId, w.Id) == ""));
    }
}
