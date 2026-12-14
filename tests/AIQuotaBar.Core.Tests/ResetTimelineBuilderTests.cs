using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Tests;

public sealed class ResetTimelineBuilderTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static QuotaWindow Window(string id, double left, DateTimeOffset? reset, QuotaWindowStatus status = QuotaWindowStatus.Active) =>
        new(id, id, 100 - left, null, reset, status);
    private static QuotaReading Reading(string id, params QuotaWindow[] windows) =>
        new(new ProviderSnapshot(id, id, ProviderStatus.Available, timestamp: Now, windows: windows));

    [Fact]
    public void AppliesHorizonSortingPositionsAndConstrainedUrgency()
    {
        var data = new[] { Reading("b", Window("weekly", 80, Now.AddDays(2)), Window("critical", 10, Now.AddHours(12))),
            Reading("a", Window("short", 50, Now.AddHours(6))) };
        var day = ResetTimelineBuilder.Build(data, Now, TimelineHorizon.Hours24);
        Assert.Equal(new[] { "short", "critical" }, day.Select(x => x.Label));
        Assert.Equal(0.25, day[0].PositionFraction, precision: 6);
        Assert.InRange(day[0].PositionFraction, 0, 1);
        Assert.True(day[1].IsUrgent);
        var week = ResetTimelineBuilder.Build(data, Now, TimelineHorizon.Days7);
        Assert.Equal(3, week.Count);
        Assert.InRange(week[2].PositionFraction, 0, 1);
    }

    [Fact]
    public void IncludesAvailableBankedExpiryAndMarksOnlyWithinSeventyTwoHoursUrgent()
    {
        var snapshot = new ProviderSnapshot("p", "Provider", ProviderStatus.Available, timestamp: Now,
            bankedResets: [new("soon", "Soon", null, null, "available", null, Now.AddHours(72)),
                new("later", "Later", null, null, "available", null, Now.AddDays(4)),
                new("used", "Used", null, null, "used", null, Now.AddHours(1))]);
        var markers = ResetTimelineBuilder.Build([new(snapshot)], Now, TimelineHorizon.Days7);
        Assert.Equal(2, markers.Count);
        Assert.Equal(TimelineMarkerKind.BankedResetExpiry, markers[0].Kind);
        Assert.True(markers[0].IsUrgent);
        Assert.Null(markers[0].RemainingPercent);
        Assert.False(markers[1].IsUrgent);
    }

    [Fact]
    public void ExcludesStaleUnknownAndUnavailableObservationsAndEmptyInputIsSafe()
    {
        var known = Reading("p", Window("soon", 80, Now.AddHours(1)));
        var unknown = Reading("unknown", new QuotaWindow("n", "n", double.NaN, null, Now.AddHours(1)));
        var stale = known with { IsStale = true };
        var unavailable = known with { Snapshot = known.Snapshot with { Status = ProviderStatus.Unavailable } };
        Assert.Empty(ResetTimelineBuilder.Build([], Now, TimelineHorizon.Hours24));
        Assert.Empty(ResetTimelineBuilder.Build([stale, unavailable], Now, TimelineHorizon.Hours24));
        Assert.Null(Assert.Single(ResetTimelineBuilder.Build([unknown], Now, TimelineHorizon.Hours24)).RemainingPercent);
    }
}
