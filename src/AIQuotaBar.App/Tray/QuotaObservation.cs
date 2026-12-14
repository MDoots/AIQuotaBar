namespace AIQuotaBar.App.Tray;

using AIQuotaBar.Core.Models;

public sealed record QuotaObservation(
    string ProviderId,
    string ProviderDisplayName,
    string WindowId,
    string WindowDisplayName,
    double RemainingPercent,
    QuotaWindowStatus Status = QuotaWindowStatus.Active,
    bool IsStale = false,
    DateTimeOffset? Reset = null,
    DateTimeOffset? ObservedAt = null,
    string? AccountScope = null,
    AIQuotaBar.Core.Analytics.BurnRateMetrics? Pace = null);
