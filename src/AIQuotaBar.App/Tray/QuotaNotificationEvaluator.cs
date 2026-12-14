namespace AIQuotaBar.App.Tray;

using System.Windows.Forms;
using AIQuotaBar.Core.Models;

public sealed class QuotaNotificationEvaluator
{
    private sealed class RowTrackingState
    {
        public string? Scope { get; set; }
        public DateTimeOffset? ObservedAt { get; set; }
        public DateTimeOffset? SurplusReset { get; set; }
        public int Threshold { get; set; }
        public bool Predicted { get; set; }
        public DateTimeOffset? Cycle { get; set; }
        public bool HasBaseline { get; set; }
        public bool NotifiedLow { get; set; }
        public bool NotifiedExhausted { get; set; }
        public double LastObservedRemainingPercent { get; set; }
    }

    private readonly Dictionary<string, RowTrackingState> _trackedStates = new(StringComparer.OrdinalIgnoreCase);

    public event Action<string>? Activity;
    internal event Action<QuotaNotificationType, bool>? ActivityOccurred;
    public void Reset()
    {
        _trackedStates.Clear();
    }

    public QuotaNotification? Evaluate(
        IEnumerable<QuotaObservation>? currentVisibleObservations,
        bool notificationsEnabled = true, int threshold = 10, bool recovery = false, bool surplus = false,
        DateTimeOffset? now = null, bool silent = false, Func<string, int>? providerThreshold = null,
        bool predictive = false, bool muted = false, Func<QuotaObservation, bool>? surplusEligible = null)
    {
        if (currentVisibleObservations == null)
        {
            _trackedStates.Clear();
            return null;
        }

        var validObservations = currentVisibleObservations
            .Where(obs => IsValidPercentage(obs.RemainingPercent))
            .ToList();

        var currentObservationKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var triggeredExhaustedRows = new List<QuotaObservation>();
        var triggeredLowRows = new List<QuotaObservation>();

        QuotaNotification? information = null;
        var clock = now ?? DateTimeOffset.UtcNow;
        foreach (var obs in validObservations.Where(o => o.Status != QuotaWindowStatus.Unavailable))
        {
            var key = GetRowKey(obs.ProviderId, obs.WindowId);
            currentObservationKeys.Add(key);

            if (obs.IsStale)
            {
                // Transient stale poll: preserve tracking baseline without evaluating crossings or altering states
                continue;
            }

            var effectiveThreshold = providerThreshold?.Invoke(obs.ProviderId) ?? threshold;
            var remaining = obs.RemainingPercent;
            var isExhausted = remaining <= 0.0 || obs.Status == QuotaWindowStatus.Exhausted;
            var isLow = remaining < effectiveThreshold;

            if (!_trackedStates.TryGetValue(key, out var state) || state.Scope != obs.AccountScope || state.Threshold != effectiveThreshold)
            {
                // First observation for this row in the session -> Record baseline only, do not notify
                state = new RowTrackingState
                {
                    Scope = obs.AccountScope,
                    Threshold = effectiveThreshold,
                    Cycle = obs.Reset,
                    ObservedAt = obs.ObservedAt,
                    HasBaseline = true,
                    LastObservedRemainingPercent = remaining,
                    NotifiedLow = isLow,
                    NotifiedExhausted = isExhausted
                };
                _trackedStates[key] = state;
                continue;
            }

            if (obs.ObservedAt.HasValue && obs.ObservedAt < state.ObservedAt) continue;
            var pace = obs.Pace;
            bool fastBurn = pace is { WillDepleteBeforeReset: true, EstimatedDepletion: { } eta,
                DepletionMarginBeforeReset: { } margin } && eta <= TimeSpan.FromMinutes(30) &&
                margin >= TimeSpan.FromMinutes(15) && obs.Reset > clock;
            if (state.Cycle != obs.Reset || remaining > state.LastObservedRemainingPercent + 0.5 ||
                (!fastBurn && obs.ObservedAt > state.ObservedAt && pace != null))
                state.Predicted = false;
            state.Cycle = obs.Reset;
            if (predictive && notificationsEnabled && !silent && !state.Predicted && !isLow && !isExhausted && fastBurn)
            {
                state.Predicted = true;
                const string message = "At the current pace, quota will run out within 30 minutes and before its reset.";
                information = new("AIQuotaBar - Fast burn warning", message, QuotaNotificationType.PredictiveDepletion);
                Record(QuotaNotificationType.PredictiveDepletion, message);
            }
            if (!silent && recovery && state.NotifiedLow && !isLow && !isExhausted &&
                obs.ObservedAt != null && obs.ObservedAt > state.ObservedAt)
            {
                var message = $"{obs.ProviderDisplayName} · {obs.WindowDisplayName} recovered to {remaining:0}%.";
                Record(QuotaNotificationType.VerifiedRecovery, message);
                information ??= new("AIQuotaBar - Quota recovered", message, QuotaNotificationType.VerifiedRecovery, ToolTipIcon.Info);
            }
            if (!silent && surplus && !isExhausted && remaining >= 40 && obs.Reset is { } reset &&
                reset > clock && reset - clock < TimeSpan.FromHours(1) && state.SurplusReset != reset && (surplusEligible?.Invoke(obs) ?? true))
            {
                state.SurplusReset = reset;
                var message = $"{obs.ProviderDisplayName} · {obs.WindowDisplayName} has {remaining:0}% left before {reset.ToLocalTime():t}.";
                Record(QuotaNotificationType.Surplus, message);
                information ??= new("AIQuotaBar - Reset approaching", message, QuotaNotificationType.Surplus, ToolTipIcon.Info);
            }
            state.ObservedAt = obs.ObservedAt;
            // Row was previously observed -> Check re-arming first
            if (remaining >= effectiveThreshold && obs.Status != QuotaWindowStatus.Exhausted)
            {
                state.NotifiedLow = false;
                state.NotifiedExhausted = false;
            }
            else if (remaining > 0.0 && obs.Status != QuotaWindowStatus.Exhausted)
            {
                state.NotifiedExhausted = false;
            }

            // Check threshold crossings
            if (isExhausted)
            {
                if (!state.NotifiedExhausted)
                {
                    state.NotifiedExhausted = true;
                    state.NotifiedLow = true; // Suppress separate low notification
                    if (notificationsEnabled)
                    {
                        triggeredExhaustedRows.Add(obs);
                        if (!silent) Record(QuotaNotificationType.QuotaExhausted, $"{obs.ProviderDisplayName} · {obs.WindowDisplayName}: exhausted ({remaining:0}%).");
                    }
                }
            }
            else if (isLow)
            {
                if (!state.NotifiedLow)
                {
                    state.NotifiedLow = true;
                    if (notificationsEnabled)
                    {
                        triggeredLowRows.Add(obs);
                        if (!silent) Record(QuotaNotificationType.LowQuota, $"{obs.ProviderDisplayName} · {obs.WindowDisplayName}: low ({remaining:0}%).");
                    }
                }
            }

            state.LastObservedRemainingPercent = remaining;
        }

        // Remove tracking for rows that are no longer in visible observations (e.g. hidden).
        // This ensures if they are made visible again later, they enter silently as a new baseline.
        var keysToRemove = _trackedStates.Keys
            .Where(k => !currentObservationKeys.Contains(k))
            .ToList();

        foreach (var key in keysToRemove)
        {
            _trackedStates.Remove(key);
        }

        void Record(QuotaNotificationType kind, string message)
        {
            ActivityOccurred?.Invoke(kind, muted);
            Activity?.Invoke(muted ? message + " (muted)" : message);
        }

        if (silent || muted) return null;

        if (triggeredExhaustedRows.Count == 0 && triggeredLowRows.Count == 0)
        {
            return information;
        }

        // Aggregate triggered rows into a single notification event
        if (triggeredExhaustedRows.Count > 0)
        {
            var primary = triggeredExhaustedRows
                .OrderBy(r => r.RemainingPercent)
                .ThenBy(r => r.ProviderDisplayName)
                .ThenBy(r => r.WindowDisplayName)
                .First();

            var primaryLabel = TrayHealthCalculator.FormatRowLabel(primary.ProviderDisplayName, primary.WindowDisplayName);
            var totalTriggered = triggeredExhaustedRows.Count + triggeredLowRows.Count;

            string message;
            if (totalTriggered == 1)
            {
                message = $"{primaryLabel} has no quota remaining.";
            }
            else
            {
                var others = totalTriggered - 1;
                var otherText = others == 1
                    ? "1 other quota window is also low or exhausted."
                    : $"{others} other quota windows are also low or exhausted.";
                message = $"{primaryLabel} has no quota remaining.\n{otherText}";
            }

            return new QuotaNotification(
                Title: "AIQuotaBar - Quota exhausted",
                Message: message,
                Type: QuotaNotificationType.QuotaExhausted,
                Icon: ToolTipIcon.Warning);
        }
        else
        {
            var primary = triggeredLowRows
                .OrderBy(r => r.RemainingPercent)
                .ThenBy(r => r.ProviderDisplayName)
                .ThenBy(r => r.WindowDisplayName)
                .First();

            var primaryLabel = TrayHealthCalculator.FormatRowLabel(primary.ProviderDisplayName, primary.WindowDisplayName);
            var primaryPercent = (int)Math.Round(primary.RemainingPercent, MidpointRounding.AwayFromZero);
            var totalTriggered = triggeredLowRows.Count;

            string message;
            if (totalTriggered == 1)
            {
                message = $"{primaryLabel} has {primaryPercent}% remaining.";
            }
            else
            {
                var others = totalTriggered - 1;
                var otherWord = others == 1 ? "window is" : "windows are";
                message = $"{primaryLabel} has {primaryPercent}% remaining.\n{others} other quota {otherWord} also low.";
            }

            return new QuotaNotification(
                Title: "AIQuotaBar - Low quota",
                Message: message,
                Type: QuotaNotificationType.LowQuota,
                Icon: ToolTipIcon.Warning);
        }
    }

    internal QuotaNotification? ExpiringCredit(IEnumerable<ProviderSnapshot> snapshots, DateTimeOffset now,
        Settings.AppSettings settings)
    {
        if (!settings.WarnBeforeBankedResetExpires || settings.AlertsMuted(now)) return null;
        var ledger = settings.WarnedResetExpiries;
        foreach (var key in ledger.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToArray())
            ledger.Remove(key);

        var due = snapshots.Where(s => s.Status == ProviderStatus.Available && s.AvailableBankedResetCount(now) > 0)
            .SelectMany(s => s.BankedResets.Where(c => c.IsAvailable(now) && c.ExpiresAt - now <= TimeSpan.FromHours(48))
                .Select(c => (Provider: s, Credit: c)))
            .OrderBy(pair => pair.Credit.ExpiresAt);
        foreach (var (provider, credit) in due)
        {
            var identity = System.Text.Encoding.UTF8.GetBytes(provider.ProviderId + "\0" + credit.Id);
            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(identity));
            if (!ledger.TryAdd(key, credit.ExpiresAt!.Value)) continue;
            var message = $"{provider.ProviderDisplayName} · {credit.Title} expires {credit.ExpiresAt.Value.ToLocalTime():ddd d MMM, HH:mm}.";
            ActivityOccurred?.Invoke(QuotaNotificationType.BankedResetExpiring, false);
            Activity?.Invoke(message);
            return new("AIQuotaBar - Banked reset expiring", message, QuotaNotificationType.BankedResetExpiring);
        }
        return null;
    }

    private static string GetRowKey(string? providerId, string? windowId)
    {
        return $"{(providerId ?? string.Empty).Trim().ToLowerInvariant()}:{(windowId ?? string.Empty).Trim().ToLowerInvariant()}";
    }

    private static bool IsValidPercentage(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
