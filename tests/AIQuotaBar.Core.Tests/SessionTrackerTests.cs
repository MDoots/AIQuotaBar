using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Tests;

public sealed class SessionTrackerTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static QuotaReading Read(double remaining, int minute = 0, int reset = 300, string scope = "one", bool stale = false) =>
        new(new ProviderSnapshot("p", "Provider", ProviderStatus.Available, timestamp: Now.AddMinutes(minute),
            windows: [new QuotaWindow("five-hour", "5-Hour", 100 - remaining, null, Now.AddMinutes(reset))]) { AccountScope = scope }, stale);

    [Fact]
    public void DelayedBaselineThenMeasuresOnlyObservedUse()
    {
        var tracker = new SessionTracker();
        tracker.Start([], Now);
        var row = Assert.Single(tracker.ComputeDeltas([Read(80, 2)], Now.AddMinutes(2)));
        Assert.Equal(0, row.DeltaPercent);
        Assert.True(row.HasObservationGap);
        row = Assert.Single(tracker.ComputeDeltas([Read(70, 8)], Now.AddMinutes(8)));
        Assert.Equal(-10, row.DeltaPercent);
        Assert.Null(row.BurnPerHour);
    }

    [Fact]
    public void SmallResetGainDoesNotSkewSubsequentConsumption()
    {
        var tracker = new SessionTracker();
        tracker.Start([Read(97, reset: 1)], Now);
        var row = Assert.Single(tracker.ComputeDeltas([Read(100, 2, 301)], Now.AddMinutes(2)));
        Assert.True(row.ResetOccurredDuringSession);
        row = Assert.Single(tracker.ComputeDeltas([Read(90, 10, 301)], Now.AddMinutes(10)));
        Assert.Equal(-10, row.DeltaPercent);
        Assert.True(row.HasObservationGap);
        Assert.Null(row.BurnPerHour);
    }

    [Fact]
    public void CleanReadsReportRateAndDoNotAdvanceOnRedraw()
    {
        var tracker = new SessionTracker();
        tracker.Start([Read(80)], Now);
        var row = Assert.Single(tracker.ComputeDeltas([Read(70, 5)], Now.AddMinutes(5)));
        Assert.Equal(120, row.BurnPerHour);
        Assert.Equal(row, Assert.Single(tracker.ComputeDeltas([Read(70, 5)], Now.AddMinutes(9))));
        tracker.Stop();
        Assert.Empty(tracker.ComputeDeltas([Read(70, 5)], Now.AddMinutes(9)));
    }

    [Fact]
    public void StaleGapAndAccountChangeDoNotCountAsUse()
    {
        var tracker = new SessionTracker();
        tracker.Start([Read(80)], Now);
        Assert.Empty(tracker.ComputeDeltas([Read(70, 2, stale: true)], Now.AddMinutes(2)));
        var row = Assert.Single(tracker.ComputeDeltas([Read(60, 4)], Now.AddMinutes(4)));
        Assert.Equal(0, row.DeltaPercent);
        Assert.True(row.HasObservationGap);
        row = Assert.Single(tracker.ComputeDeltas([Read(20, 5, scope: "two")], Now.AddMinutes(5)));
        Assert.Equal(0, row.DeltaPercent);
        Assert.True(row.HasObservationGap);
    }
}
