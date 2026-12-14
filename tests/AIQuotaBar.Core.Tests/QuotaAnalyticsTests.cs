using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Tests;

public class QuotaAnalyticsTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static QuotaWindow Window(string id, int remaining, int? minutes) =>
        new(id, id, 100 - remaining, null, minutes.HasValue ? Now.AddMinutes(minutes.Value) : null,
            remaining == 0 ? QuotaWindowStatus.Exhausted : QuotaWindowStatus.Active);
    private static QuotaReading Read(string id, params QuotaWindow[] windows) =>
        new(new ProviderSnapshot(id, id, ProviderStatus.Available, timestamp: Now, windows: windows));

    [Fact]
    public void AgendaFiltersSortsAndSeparatesUnreportedOrElapsedResets()
    {
        var readings = new[] { Read("a", Window("later", 0, 60), Window("soon", 12, 20), Window("elapsed", 3, -1),
            Window("unknown", 0, null), Window("healthy", 70, 5)), Read("stale", Window("old", 0, 10)) with { IsStale = true } };
        var agenda = ResetAgenda.Create(readings, Now, threshold: 15);
        Assert.Equal(["soon", "later"], agenda.Upcoming.Select(x => x.Window.Id));
        Assert.Equal(["elapsed", "unknown"], agenda.Unresolved.Select(x => x.Window.Id));
    }

    [Fact]
    public void WeeklyBlockerRemainsAfterShortResetAndExcludesAgentFromRouting()
    {
        var data = new[] { Read("a", Window("short", 98, 60), Window("weekly", 0, 1440)),
            Read("b", Window("monthly", 58, null)), Read("c", Window("weekly", 90, 60)) with { IsStale = true } };
        var agenda = ResetAgenda.Create(data, Now, true);
        var sibling = Assert.Single(ResetComparison.Create(agenda, agenda.Upcoming[0]));
        Assert.Equal(ResetWindowRelation.Later, sibling.Relation);
        Assert.True(ResetAgenda.IsConstrained(sibling.Item.Window, 10));
        Assert.Equal("b", QuotaAdvisor.BestAvailable(data, Now, 10)!.ProviderId);
    }

    [Fact]
    public void RecommendationPrefersPromptRenewalWithoutRankingAcrossPlansByPercent()
    {
        var plentiful = Read("a", Window("weekly", 85, 2000));
        var renewing = Read("b", Window("short", 81, 120));
        Assert.Equal("b", QuotaAdvisor.BestAvailable([plentiful, renewing], Now, 10)?.ProviderId);
        var equal = Read("b", Window("weekly", 84, 2000));
        var reserved = equal with { Snapshot = equal.Snapshot with { ReportedAvailableBankedResets = 2 } };
        Assert.Equal("a", QuotaAdvisor.BestAvailable([plentiful, reserved], Now, 10)?.ProviderId);
        Assert.Equal("a", QuotaAdvisor.BestAvailable([plentiful, reserved with { IsStale = true }], Now, 10)?.ProviderId);
    }

    [Fact]
    public void IndependentAntigravityPoolCanBeRecommendedDespiteExhaustedOtherPool()
    {
        var antigravity = Read("antigravity",
            Window("gemini_gemini-5h", 95, 30), Window("gemini_gemini-weekly", 80, 720),
            Window("claude_and_gpt_3p-5h", 0, 60), Window("claude_and_gpt_3p-weekly", 80, 720));
        var codex = Read("codex", Window("short", 12, 60), Window("weekly", 11, 1000));
        var result = QuotaAdvisor.BestAvailable([antigravity, codex], Now, 10)!;
        Assert.Equal("Gemini", result.PoolName);
        Assert.Contains("gemini_gemini-weekly", result.Reason);
        var sharedBlocked = antigravity with { Snapshot = antigravity.Snapshot with
            { Windows = [.. antigravity.Snapshot.Windows, Window("shared-weekly", 0, 1000)] } };
        Assert.Null(QuotaAdvisor.BestAvailable([sharedBlocked], Now, 10));
    }

    [Fact]
    public void UnavailableWeeklyCapSuppressesShortSurplus()
    {
        var shortWindow = Window("short", 90, 30);
        var data = new[] { Read("codex", shortWindow,
            Window("weekly", 75, 720) with { Status = QuotaWindowStatus.Unavailable }) };
        var item = new ResetAgendaItem("codex", "Codex", shortWindow);
        Assert.True(QuotaAdvisor.IsSurplus(item, Now, TimeSpan.FromHours(2)));
        Assert.False(QuotaAdvisor.IsSurplus(item, data, Now, TimeSpan.FromHours(2), 10));
    }

    [Theory]
    [InlineData(39, 15, false)]
    [InlineData(40, 119, true)]
    [InlineData(99, 120, false)]
    [InlineData(99, 0, false)]
    public void SurplusRequiresKnownCapacityAndFutureReset(int remaining, int minutes, bool expected)
    {
        var item = new ResetAgendaItem("a", "Agent", Window("weekly", remaining, minutes));
        Assert.Equal(expected, QuotaAdvisor.IsSurplus(item, Now, TimeSpan.FromHours(2)));
    }

    [Theory]
    [InlineData("reset")]
    [InlineData("refill")]
    [InlineData("rollback")]
    [InlineData("account")]
    [InlineData("stale")]
    [InlineData("unavailable")]
    public void PaceRequiresThreeMinutesAndFencesDiscontinuities(string boundary)
    {
        var pace = new BurnRateEstimator();
        var first = Read("a", Window("short", 90, 60));
        QuotaReading At(int minute, int left) => new(first.Snapshot with
            { Timestamp = Now.AddMinutes(minute), Windows = [Window("short", left, 60)] });
        pace.Observe(first);
        pace.Observe(At(2, 85));
        Assert.Null(pace.Estimate("a", "short"));
        pace.Observe(At(4, 80));
        Assert.Equal(TimeSpan.FromMinutes(32), pace.Estimate("a", "short"));
        var update = At(5, 75);
        pace.Observe(boundary switch
        {
            "reset" => new(update.Snapshot with { Windows = [Window("short", 75, 120)] }),
            "refill" => At(5, 95),
            "rollback" => At(1, 78),
            "account" => new(update.Snapshot with { AccountScope = "generation-two" }),
            "stale" => update with { IsStale = true },
            _ => new(update.Snapshot with { Status = ProviderStatus.Unavailable })
        });
        Assert.Null(pace.Estimate("a", "short"));
    }
}
