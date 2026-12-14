using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Tests;

public sealed class BurnRateEstimatorTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);

    private static QuotaReading Reading(int minute, double remaining, DateTimeOffset? reset = null,
        string? scope = null, string provider = "codex", string window = "five-hour")
    {
        var snapshot = new ProviderSnapshot(provider, provider, ProviderStatus.Available,
            timestamp: Start.AddMinutes(minute),
            windows: [new QuotaWindow(window, window, 100 - remaining, null, reset)]);
        return new(snapshot with { AccountScope = scope });
    }

    [Fact]
    public void IgnoresFourHourIdlePlateauAndUsesRecentActiveBurn()
    {
        var estimator = new BurnRateEstimator();
        estimator.Observe(Reading(0, 100));
        estimator.Observe(Reading(240, 100));
        estimator.Observe(Reading(247, 80));
        estimator.Observe(Reading(255, 60));

        var metrics = estimator.GetMetrics("codex", "five-hour", Start.AddMinutes(255));

        Assert.Equal(160d, metrics.PercentPerHour!.Value, precision: 6);
        Assert.Equal(TimeSpan.FromMinutes(22.5), metrics.EstimatedDepletion);
        Assert.Equal(metrics.EstimatedDepletion, estimator.Estimate("codex", "five-hour"));
    }

    [Fact]
    public void EstimatesPaceAndDepletionWithoutAReset()
    {
        var estimator = new BurnRateEstimator();
        estimator.Observe(Reading(0, 80));
        estimator.Observe(Reading(15, 70, reset: null));

        var metrics = estimator.GetMetrics("codex", "five-hour", Start.AddMinutes(15));

        Assert.Equal(40d, metrics.PercentPerHour!.Value, precision: 6);
        Assert.Equal(TimeSpan.FromMinutes(105), metrics.EstimatedDepletion);
        Assert.Null(metrics.ProjectedRemainingAtReset);
        Assert.False(metrics.WillDepleteBeforeReset);
        Assert.Null(metrics.DepletionMarginBeforeReset);
    }

    [Fact]
    public void ResetReboundInvalidatesPreviousSamplesAndSeedsFreshBaseline()
    {
        var estimator = new BurnRateEstimator();
        estimator.Observe(Reading(0, 90));
        estimator.Observe(Reading(15, 75));
        estimator.Observe(Reading(16, 100));

        Assert.Null(estimator.GetMetrics("codex", "five-hour", Start.AddMinutes(16)).PercentPerHour);

        estimator.Observe(Reading(31, 80));
        Assert.Equal(80, estimator.GetMetrics("codex", "five-hour", Start.AddMinutes(31)).PercentPerHour);
    }

    [Fact]
    public void AccountScopeChangeInvalidatesPriorAccountHistory()
    {
        var estimator = new BurnRateEstimator();
        estimator.Observe(Reading(0, 90, scope: "scope-one"));
        estimator.Observe(Reading(15, 75, scope: "scope-one"));
        estimator.Observe(Reading(16, 100, scope: "scope-two"));

        Assert.Null(estimator.Estimate("codex", "five-hour"));

        estimator.Observe(Reading(31, 80, scope: "scope-two"));
        Assert.Equal(80, estimator.GetMetrics("codex", "five-hour", Start.AddMinutes(31)).PercentPerHour);
    }

    [Fact]
    public void ProjectsRemainingAndPredictsDepletionBeforeReset()
    {
        var reset = Start.AddMinutes(135);
        var estimator = new BurnRateEstimator();
        estimator.Observe(Reading(0, 80, reset));
        estimator.Observe(Reading(15, 70, reset));

        var metrics = estimator.GetMetrics("codex", "five-hour", Start.AddMinutes(15));

        Assert.Equal(40d, metrics.PercentPerHour!.Value, precision: 6);
        Assert.Equal(0, metrics.ProjectedRemainingAtReset);
        Assert.True(metrics.WillDepleteBeforeReset);
        Assert.Equal(TimeSpan.FromMinutes(15), metrics.DepletionMarginBeforeReset);
    }

    [Fact]
    public void ExpiresSamplesOutsideSlidingHour()
    {
        var estimator = new BurnRateEstimator();
        estimator.Observe(Reading(0, 80));
        estimator.Observe(Reading(15, 70));

        var metrics = estimator.GetMetrics("codex", "five-hour", Start.AddMinutes(76));

        Assert.Null(metrics.PercentPerHour);
        Assert.Null(metrics.EstimatedDepletion);
    }

    [Fact]
    public void CallerClockRollbackInvalidatesOldEpoch()
    {
        var estimator = new BurnRateEstimator();
        estimator.Observe(Reading(0, 80));
        estimator.Observe(Reading(15, 70));

        var rollbackMetrics = estimator.GetMetrics("codex", "five-hour", Start.AddMinutes(10));

        Assert.Null(rollbackMetrics.PercentPerHour);
        Assert.Null(estimator.Estimate("codex", "five-hour"));
    }
}
