using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Analytics;

public sealed record ResetAgendaItem(string ProviderId, string ProviderName, QuotaWindow Window)
{
    public string? PoolName { get; init; }
    public string? Reason { get; init; }
    public string? AccountScope { get; init; }
    public string ResetLabel => Window.ResetsAt?.ToLocalTime().ToString("g") ?? "Reset time unavailable";
    public string SelectionLabel => $"{ProviderName} · {Window.DisplayName}";
}

public sealed record ResetAgenda(
    IReadOnlyList<ResetAgendaItem> Upcoming,
    IReadOnlyList<ResetAgendaItem> Unresolved)
{
    public static ResetAgenda Create(IReadOnlyList<QuotaReading> observations, DateTimeOffset now, bool includeHealthy = false, int threshold = 10,
        Func<string, int>? providerThreshold = null)
    {
        var matchingWindows = observations
            .Where(observation => !observation.IsStale && observation.Snapshot.Status == ProviderStatus.Available)
            .SelectMany(observation => observation.Snapshot.Windows
                .Where(window => QuotaReading.HasKnownQuota(window) && (includeHealthy || IsConstrained(window, providerThreshold?.Invoke(observation.Snapshot.ProviderId) ?? threshold)))
                .Select(window => new ResetAgendaItem(
                    observation.Snapshot.ProviderId, observation.Snapshot.ProviderDisplayName, window)
                { AccountScope = observation.Snapshot.AccountScope }))
            .OrderBy(item => item.ProviderId, StringComparer.Ordinal)
            .ThenBy(item => item.Window.Id, StringComparer.Ordinal)
            .ToArray();

        // OrderBy preserves the ID ordering above when reset times are equal.
        return new ResetAgenda(
            matchingWindows.Where(item => item.Window.ResetsAt > now)
                .OrderBy(item => item.Window.ResetsAt)
                .ToArray(),
            matchingWindows.Where(item => item.Window.ResetsAt is null || item.Window.ResetsAt <= now)
                .ToArray());
    }

    public static bool IsConstrained(QuotaWindow window, int threshold) =>
        window.Status == QuotaWindowStatus.Exhausted || window.RemainingPercent < threshold;
}
