using System.IO;
using AIQuotaBar.App.Controls;
using AIQuotaBar.App.Pro;
using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;
using System.Windows.Input;

namespace AIQuotaBar.App.Tests;

public sealed class HistoryPlotTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);

    private static QuotaReading Reading(int minute, double remaining, string id = "primary", string? scope = "account-one",
        ProviderStatus status = ProviderStatus.Available) =>
        new(new ProviderSnapshot("codex", "Codex", status, timestamp: Start.AddMinutes(minute),
            windows: status == ProviderStatus.Available
                ? [new QuotaWindow(id, id, 100 - remaining, TimeSpan.FromHours(5), Start.AddHours(5))]
                : []) { AccountScope = scope });

    private static HistorySample Sample(int minute, double remaining, long launch = 1) =>
        new(HistoryWindow.CodexPrimary, HistoryCadence.FiveHour, launch, Start.AddMinutes(minute).UtcTicks, remaining);

    [Fact]
    public void MergedSeriesCombinesNamedWindowsAndKeepsLaunchMetadataForGapDetection()
    {
        var folder = Directory.CreateTempSubdirectory("AIQuotaBar-merged-history-");
        var path = Path.Combine(folder.FullName, "history.json");
        try
        {
            var firstLaunch = new QuotaHistory(path);
            firstLaunch.Record([Reading(0, 90)], Start);
            var nextLaunch = new QuotaHistory(path);
            nextLaunch.Record([Reading(20, 80)], Start.AddMinutes(20));

            var series = Assert.Single(nextLaunch.GetMergedSeries(Start.AddMinutes(20), TimeSpan.FromDays(7)));

            Assert.Equal([90d, 80d], series.Samples.Select(sample => sample.Remaining));
            Assert.NotEqual(series.Samples[0].Launch, series.Samples[1].Launch);
            Assert.True(QuotaHistory.HasGap(series.Samples[0], series.Samples[1]));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void GapDetectionBreaksLongOfflineIntervals()
    {
        var previous = Sample(0, 80);
        Assert.False(QuotaHistory.HasGap(previous, Sample(45, 70)));
        Assert.True(QuotaHistory.HasGap(previous, Sample(46, 70)));
        Assert.True(QuotaHistory.HasGap(previous, Sample(1, 70, launch: 2)));
    }

    [Fact]
    public void AccountChangeAndSignOutEraseMergedHistory()
    {
        var history = new QuotaHistory(null);
        history.Record([Reading(0, 80)], Start);
        history.Record([Reading(10, 65, scope: "account-two")], Start.AddMinutes(10));
        var afterAccountChange = history.GetMergedSeries(Start.AddMinutes(10), TimeSpan.FromDays(7));
        Assert.Equal(65, Assert.Single(Assert.Single(afterAccountChange).Samples).Remaining);

        history.Record([Reading(11, 0, scope: "account-two", status: ProviderStatus.Unauthenticated)], Start.AddMinutes(11));

        Assert.Empty(history.GetMergedSeries(Start.AddMinutes(11), TimeSpan.FromDays(7)));
    }

    [Fact]
    public void AnonymousWindowSlotsRemainSeparateAcrossLaunches()
    {
        var folder = Directory.CreateTempSubdirectory("AIQuotaBar-anonymous-history-");
        var path = Path.Combine(folder.FullName, "history.json");
        try
        {
            var firstLaunch = new QuotaHistory(path);
            firstLaunch.Record([Reading(0, 90, id: "provider-private-pool")], Start);
            var nextLaunch = new QuotaHistory(path);
            nextLaunch.Record([Reading(20, 80, id: "provider-private-pool")], Start.AddMinutes(20));

            var series = nextLaunch.GetMergedSeries(Start.AddMinutes(20), TimeSpan.FromDays(7));

            Assert.Equal(2, series.Count);
            Assert.All(series, item => Assert.Single(item.Samples));
            Assert.Equal(1, series[0].Key.LocalSlot);
            Assert.Equal(1, series[1].Key.LocalSlot);
            Assert.NotEqual(series[0].Key.Launch, series[1].Key.Launch);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void KeyboardNavigationSelectsPointsByIndexWithoutCopyingTheSeries()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var plot = new HistoryPlot();
                plot.SetObservations([Sample(0, 80), Sample(10, 60), Sample(20, 40)], Start.AddMinutes(20),
                    TimeSpan.FromHours(1), 25);

                plot.Navigate(Key.Home);
                Assert.Contains("80%", plot.PointDescription);
                plot.Navigate(Key.Right);
                Assert.Contains("60%", plot.PointDescription);
                plot.Navigate(Key.End);
                Assert.Contains("40%", plot.PointDescription);
                plot.Navigate(Key.Left);
                Assert.Contains("60%", plot.PointDescription);
            }
            catch (Exception exception) { failure = exception; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    [Fact]
    public void ResetDetectionUsesSharedThresholdAndExcludesGapsAndLaunchChanges()
    {
        var previous = Sample(0, 60);
        Assert.False(QuotaHistory.IsReset(previous, Sample(10, 84)));
        Assert.True(QuotaHistory.IsReset(previous, Sample(10, 90)));
        Assert.True(QuotaHistory.IsReset(Sample(0, 91), Sample(10, 100)));
        Assert.False(QuotaHistory.IsReset(previous, Sample(46, 100)));
        Assert.False(QuotaHistory.IsReset(previous, Sample(10, 95, launch: 2)));
        Assert.False(QuotaHistory.IsReset(previous, Sample(10, 80) with { Window = HistoryWindow.CodexSecondary }));
    }

    [Fact]
    public void ResetHoverCalloutLabelsResetEvent()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var plot = new HistoryPlot();
                plot.SetObservations([Sample(0, 60), Sample(10, 90)], Start.AddMinutes(10),
                    TimeSpan.FromHours(1), 25);

                plot.Navigate(Key.Home);
                plot.Navigate(Key.Right);

                Assert.Contains("↻ Reset", plot.PointDescription);
                Assert.Contains("90%", plot.PointDescription);
            }
            catch (Exception exception) { failure = exception; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
