using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Tests;

public sealed class QuotaReservePlannerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private static ResetAgendaItem Window(double remaining, DateTimeOffset? reset) =>
        new("codex", "Codex", new("short", "5-hour", 100 - remaining, TimeSpan.FromHours(5), reset));

    [Fact]
    public void FreeUsesCurrentAllowanceWithoutInventingARate()
    {
        var plan = QuotaReservePlanner.Evaluate(Window(28, Now.AddHours(2)), Now, 20, TimeSpan.FromHours(1));
        Assert.Equal(8, plan.SpendablePoints);
        Assert.Null(plan.TimeToReserve);
        Assert.False(plan.AtOrBelowReserve);
    }

    [Fact]
    public void ForecastStopsAtTheResetBoundary()
    {
        var plan = QuotaReservePlanner.Evaluate(Window(28, Now.AddMinutes(20)), Now, 20, TimeSpan.FromHours(1), 10);
        Assert.True(plan.ResetWithinHorizon);
        Assert.Null(plan.TimeToReserve);
        var elapsed = QuotaReservePlanner.Evaluate(Window(28, Now), Now, 20, TimeSpan.FromHours(1), 10);
        Assert.True(elapsed.AwaitingRefresh);
        Assert.Null(elapsed.TimeToReserve);
    }

    [Fact]
    public void MeasuredPaceCanIndicateTimeToReserveButDoesNotInventOneBelowFloor()
    {
        var plan = QuotaReservePlanner.Evaluate(Window(28, Now.AddHours(2)), Now, 20, TimeSpan.FromHours(1), 12);
        Assert.Equal(TimeSpan.FromMinutes(40), plan.TimeToReserve);
        var below = QuotaReservePlanner.Evaluate(Window(18, Now.AddHours(2)), Now, 20, TimeSpan.FromHours(1), 12);
        Assert.True(below.AtOrBelowReserve);
        Assert.Equal(0, below.SpendablePoints);
        Assert.Null(below.TimeToReserve);
    }

    [Fact]
    public void ReservePaceRequiresMultipleDropsAndARecentReading()
    {
        var tracker = new BurnRateEstimator();
        var reset = Now.AddHours(2);
        void Feed(int minutes, double remaining) => tracker.Observe(new(
            new("codex", "Codex", ProviderStatus.Available, timestamp: Now.AddMinutes(minutes), windows: [Window(remaining, reset).Window])));
        Feed(-10, 70);
        Feed(-5, 69);
        Assert.Null(tracker.GetPlanningRate("codex", "short", Now));
        Feed(0, 68);
        Assert.Equal(12d, tracker.GetPlanningRate("codex", "short", Now));
        Assert.Null(tracker.GetPlanningRate("codex", "short", Now.AddMinutes(6)));
    }
}
