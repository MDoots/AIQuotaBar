using System.IO;
using System.Text.Json;
using AIQuotaBar.App.Pro;
using AIQuotaBar.App.Tray;
using AIQuotaBar.App.Settings;
using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.App.Tests;

public class HistoryAndAlertTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static QuotaReading Read(int minute, int remaining, string scope = "generation-one") =>
        new(new ProviderSnapshot("codex", "Provider metadata", ProviderStatus.Available, timestamp: Start.AddMinutes(minute),
            windows: [new("codex_primary", "Untrusted label", 100 - remaining, TimeSpan.FromHours(5), Start.AddHours(5))])
            { AccountScope = scope });

    [Fact]
    public void HistoryBucketsExpiresAndRejectsOlderAndFutureReadings()
    {
        var history = new QuotaHistory(null);
        foreach (var reading in new[] { Read(0, 80), Read(8, 70), Read(15, 50), Read(10, 90), Read(60, 5) })
            history.Record([reading], Start.AddMinutes(20));
        var series = Assert.Single(history.GetSeries(Start.AddMinutes(20), TimeSpan.FromDays(7)));
        Assert.Equal([70d, 50d], series.Samples.Select(p => p.Remaining));
        Assert.Empty(history.GetSeries(Start.AddDays(8), TimeSpan.FromDays(7)));
    }

    [Fact]
    public void AccountBoundaryPurgesHistoryAndNeitherExportContainsFreeText()
    {
        var history = new QuotaHistory(null);
        history.Record([Read(0, 80)], Start);
        history.Record([Read(20, 48, "generation-two")], Start.AddMinutes(20));
        var series = history.GetSeries(Start.AddMinutes(20), TimeSpan.FromDays(7));
        Assert.Equal(48d, Assert.Single(Assert.Single(series).Samples).Remaining);
        var csv = HistoryExporter.Export(series, false);
        Assert.StartsWith("Window,Session,UTC,Local,RemainingPercent", csv);
        Assert.Contains("Codex · Main primary", csv);
        Assert.DoesNotContain("generation", csv);
        Assert.DoesNotContain("Untrusted", csv);
        var json = JsonDocument.Parse(HistoryExporter.Export(series, true));
        Assert.Equal(48d, json.RootElement[0].GetProperty("Remaining").GetDouble());
        Assert.Equal(Start.AddMinutes(20), json.RootElement[0].GetProperty("Local").GetDateTimeOffset());
        history.Record([new(Read(21, 0).Snapshot with { Status = ProviderStatus.Unauthenticated })], Start.AddMinutes(21));
        Assert.Empty(history.GetSeries(Start.AddMinutes(21), TimeSpan.FromDays(7)));
    }

    [Fact]
    public void AdditionalWindowsKeepSeparateAnonymousSeriesWithoutPersistingProviderText()
    {
        var history = new QuotaHistory(null);
        var sample = Read(0, 70);
        var windows = new[] { "arbitrary-pool-primary", "another-pool-weekly" }
            .Select(id => sample.Snapshot.Windows[0] with { Id = id }).ToArray();
        history.Record([new(sample.Snapshot with { Windows = windows })], Start);
        var series = history.GetSeries(Start, TimeSpan.FromDays(7));
        Assert.Equal(2, series.Count);
        Assert.NotEqual(series[0].Label, series[1].Label);
        Assert.Equal(history.FindWindow("codex", windows[0]), series[0].Key.WindowKey);
        var export = HistoryExporter.Export(series, true);
        Assert.DoesNotContain("arbitrary-pool", export);
        Assert.DoesNotContain("another-pool", export);
    }

    [Fact]
    public void SampleCapAlsoBoundsUncommonCadences()
    {
        var reading = Read(0, 80);
        var windows = Enumerable.Range(1, QuotaHistory.MaximumSamples + 1)
            .Select(m => reading.Snapshot.Windows[0] with { Duration = TimeSpan.FromMinutes(m) }).ToArray();
        var history = new QuotaHistory(null);
        history.Record([new(reading.Snapshot with { Windows = windows })], Start);
        Assert.Equal(QuotaHistory.MaximumSamples, history.GetSeries(Start, TimeSpan.FromDays(7)).Sum(s => s.Samples.Count));
    }

    [Fact]
    public void AtomicStoreRoundTripsPreservesExternalRevisionAndClearsOwnedHistory()
    {
        var folder = Directory.CreateTempSubdirectory("AIQuotaBar-history-");
        var path = Path.Combine(folder.FullName, "history.json");
        try
        {
            var writer = new QuotaHistory(path);
            writer.Record([Read(0, 90)], Start);
            var other = new QuotaHistory(path);
            writer.Record([Read(20, 80)], Start.AddMinutes(20));
            other.Record([Read(25, 50)], Start.AddMinutes(25));
            Assert.Contains("changed", other.StorageMessage);
            var saved = new QuotaHistory(path).GetSeries(Start.AddMinutes(25), TimeSpan.FromDays(7));
            Assert.Equal([90d, 80d], Assert.Single(saved).Samples.Select(p => p.Remaining));
            writer.Clear();
            writer.Record([Read(20, 80)], Start.AddMinutes(20));
            Assert.False(File.Exists(path));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void DamagedHistoryIsPreservedUntilExplicitClear()
    {
        var folder = Directory.CreateTempSubdirectory("AIQuotaBar-history-");
        var path = Path.Combine(folder.FullName, "history.json");
        try
        {
            File.WriteAllText(path, "{}");
            var store = new QuotaHistory(path);
            store.Record([Read(0, 80)], Start);
            Assert.Equal("{}", File.ReadAllText(path));
            Assert.Contains("damaged", store.StorageMessage);
            store.Clear();
            Assert.False(File.Exists(path));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void SingleEvaluatorDeduplicatesRecoveryAndSurplusAndHonoursIndependentToggles()
    {
        var alerts = new QuotaNotificationEvaluator();
        var events = new List<string>();
        alerts.Activity += events.Add;
        var row = new QuotaObservation("codex", "Codex", "short", "5-hour", 35, Reset: Start.AddMinutes(45), ObservedAt: Start);
        QuotaNotification? Evaluate(QuotaObservation r, bool low = true) =>
            alerts.Evaluate([r], low, threshold: 20, recovery: true, surplus: true, now: Start);
        Assert.Null(Evaluate(row));
        var low = row with { RemainingPercent = 15, ObservedAt = Start.AddMinutes(1) };
        Assert.Equal(QuotaNotificationType.LowQuota, Evaluate(low)!.Type);
        Assert.Null(Evaluate(low));
        var recovered = row with { RemainingPercent = 50, ObservedAt = Start.AddMinutes(2) };
        Assert.Null(Evaluate(recovered with { IsStale = true }));
        Assert.Equal(QuotaNotificationType.VerifiedRecovery, Evaluate(recovered, false)!.Type);
        Assert.Null(Evaluate(recovered));
        Assert.Equal(3, events.Count);
        var next = recovered with { Reset = Start.AddMinutes(50), ObservedAt = Start.AddMinutes(3) };
        Assert.Equal(QuotaNotificationType.Surplus, Evaluate(next, false)!.Type);
        Assert.Null(Evaluate(next));
    }
    [Fact]
    public void HistoryRetentionKeepsThirtyDaysAndExpiresOlderSamples()
    {
        var history = new QuotaHistory(null);
        history.Record([Read(0, 80)], Start);

        Assert.Single(history.GetSeries(Start.AddDays(29), TimeSpan.FromDays(30)));
        Assert.Empty(history.GetSeries(Start.AddDays(31), TimeSpan.FromDays(30)));
    }
}
