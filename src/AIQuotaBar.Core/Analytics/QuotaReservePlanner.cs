namespace AIQuotaBar.Core.Analytics;

public readonly record struct QuotaReservePlan(
    double SpendablePoints,
    bool AtOrBelowReserve,
    bool AwaitingRefresh,
    bool ResetWithinHorizon,
    TimeSpan? TimeToReserve);

/// <summary>Plans a reserve for one provider window, never treating percentages as comparable across plans.</summary>
public static class QuotaReservePlanner
{
    public static QuotaReservePlan Evaluate(ResetAgendaItem selected, DateTimeOffset now, int reservePercent,
        TimeSpan horizon, double? observedPercentPerHour = null)
    {
        var remaining = selected.Window.RemainingPercent;
        var reserve = Math.Clamp(reservePercent, 0, 100);
        var ageExceeded = selected.Window.ResetsAt is { } reset && reset <= now;
        var resetsWithinHorizon = selected.Window.ResetsAt is { } future && future > now && future - now <= horizon;
        if (ageExceeded || !QuotaReading.HasKnownQuota(selected.Window))
            return new(0, false, true, false, null);
        var spendable = Math.Max(0, remaining - reserve);
        TimeSpan? eta = null;
        // Estimate against one confirmed window, never through a reset or without a reported reset time.
        if (spendable > 0 && selected.Window.ResetsAt is { } boundary && observedPercentPerHour is > 0)
        {
            var hours = spendable / observedPercentPerHour.Value;
            if (double.IsFinite(hours) && hours > 0 && hours <= 24 && hours < (boundary - now).TotalHours)
                eta = TimeSpan.FromHours(hours);
        }
        return new(spendable, remaining <= reserve, false, resetsWithinHorizon, eta);
    }
}
