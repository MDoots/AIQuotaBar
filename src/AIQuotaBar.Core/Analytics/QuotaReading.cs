using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Analytics;

public sealed record QuotaReading(ProviderSnapshot Snapshot, bool IsStale = false)
{
    public static bool HasKnownQuota(QuotaWindow window) =>
        window.Status is QuotaWindowStatus.Active or QuotaWindowStatus.Exhausted &&
        double.IsFinite(window.RawUsedPercent);
}
