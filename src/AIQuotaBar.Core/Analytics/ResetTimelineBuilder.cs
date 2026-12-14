using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Analytics;

public enum TimelineHorizon { Hours24, Days7 }
public enum TimelineMarkerKind { QuotaReset, BankedResetExpiry }

public sealed record ResetTimelineMarker(string ProviderId, string ProviderName, string Label, DateTimeOffset At,
    double PositionFraction, double? RemainingPercent, TimelineMarkerKind Kind, bool IsUrgent);

public static class ResetTimelineBuilder
{
    private static readonly TimeSpan UrgencyWindow = TimeSpan.FromHours(72);

    public static IReadOnlyList<ResetTimelineMarker> Build(IEnumerable<QuotaReading> readings, DateTimeOffset now, TimelineHorizon horizon)
    {
        ArgumentNullException.ThrowIfNull(readings);
        var span = horizon == TimelineHorizon.Hours24 ? TimeSpan.FromHours(24) : TimeSpan.FromDays(7);
        var markers = new List<ResetTimelineMarker>();
        foreach (var reading in readings)
        {
            var snapshot = reading.Snapshot;
            if (reading.IsStale || snapshot.Status != ProviderStatus.Available) continue;
            foreach (var window in snapshot.Windows)
            {
                if (window.Status is not (QuotaWindowStatus.Active or QuotaWindowStatus.Exhausted) ||
                    window.ResetsAt is not { } resetsAt || resetsAt <= now || resetsAt - now > span) continue;
                double? remaining = QuotaReading.HasKnownQuota(window) ? window.RemainingPercent : null;
                markers.Add(new(snapshot.ProviderId, snapshot.ProviderDisplayName, window.DisplayName, resetsAt,
                    Position(resetsAt, now, span), remaining, TimelineMarkerKind.QuotaReset,
                    remaining < 20 && resetsAt - now <= UrgencyWindow));
            }
            foreach (var credit in snapshot.BankedResets)
            {
                if (!credit.IsAvailable(now) || credit.ExpiresAt is not { } expiresAt || expiresAt <= now || expiresAt - now > span) continue;
                markers.Add(new(snapshot.ProviderId, snapshot.ProviderDisplayName, credit.Title, expiresAt,
                    Position(expiresAt, now, span), null, TimelineMarkerKind.BankedResetExpiry,
                    expiresAt - now <= UrgencyWindow));
            }
        }
        return markers.OrderBy(marker => marker.At).ThenBy(marker => marker.ProviderId, StringComparer.Ordinal).ToArray();
    }

    private static double Position(DateTimeOffset at, DateTimeOffset start, TimeSpan span) =>
        Math.Clamp((at - start).TotalSeconds / span.TotalSeconds, 0.0, 1.0);
}
