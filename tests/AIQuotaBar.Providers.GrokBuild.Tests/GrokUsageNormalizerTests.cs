namespace AIQuotaBar.Providers.GrokBuild.Tests;

using AIQuotaBar.Core.Models;
using AIQuotaBar.Providers.GrokBuild.Normalization;
using AIQuotaBar.Providers.GrokBuild.Protocol;
using Xunit;

public class GrokUsageNormalizerTests
{
    [Fact]
    public void Normalize_WithNullResult_ReturnsUnavailable()
    {
        var snapshot = GrokUsageNormalizer.Normalize(null);

        Assert.Equal("grok-build", snapshot.ProviderId);
        Assert.Equal("SuperGrok", snapshot.ProviderDisplayName);
        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Equal("No billing data returned by Grok", snapshot.StatusMessage);
        Assert.Empty(snapshot.Windows);
    }

    [Fact]
    public void Normalize_WithNullConfig_ReturnsUnavailableWithPlan()
    {
        var result = new GrokBillingResult
        {
            SubscriptionTier = "SuperGrok"
        };

        var snapshot = GrokUsageNormalizer.Normalize(result);

        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Equal("SuperGrok", snapshot.AccountPlan);
    }

    [Fact]
    public void Normalize_UnifiedWeeklyBilling_NormalizesCorrectly()
    {
        var result = new GrokBillingResult
        {
            SubscriptionTier = "Free",
            Config = new GrokBillingConfig
            {
                IsUnifiedBillingUser = true,
                CurrentPeriod = new GrokCurrentPeriod
                {
                    Type = "USAGE_PERIOD_TYPE_WEEKLY",
                    Start = "2026-08-26T00:00:00+00:00",
                    End = "2026-09-02T00:00:00+00:00"
                },
                CreditUsagePercent = 25.5
            }
        };

        var snapshot = GrokUsageNormalizer.Normalize(result);

        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Equal("Free", snapshot.AccountPlan);
        Assert.Single(snapshot.Windows);

        var window = snapshot.Windows[0];
        Assert.Equal("shared-weekly", window.Id);
        Assert.Equal("Grok · Weekly", window.DisplayName);
        Assert.Equal(25.5, window.RawUsedPercent);
        Assert.Equal(74.5, window.RemainingPercent);
        Assert.Equal(TimeSpan.FromDays(7), window.Duration);
        Assert.Equal(DateTimeOffset.Parse("2026-09-02T00:00:00+00:00"), window.ResetsAt);
        Assert.Equal(QuotaWindowStatus.Active, window.Status);
    }

    [Fact]
    public void Normalize_UnifiedMonthlyBilling_NormalizesCorrectly()
    {
        var result = new GrokBillingResult
        {
            SubscriptionTier = "Team",
            Config = new GrokBillingConfig
            {
                IsUnifiedBillingUser = true,
                CurrentPeriod = new GrokCurrentPeriod
                {
                    Type = "USAGE_PERIOD_TYPE_MONTHLY",
                Start = "2026-09-01T00:00:00+00:00",
                End = "2026-09-30T23:59:59+00:00"
                },
                CreditUsagePercent = 100.0
            }
        };

        var snapshot = GrokUsageNormalizer.Normalize(result);

        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Equal("Team", snapshot.AccountPlan);
        Assert.Single(snapshot.Windows);

        var window = snapshot.Windows[0];
        Assert.Equal("shared-monthly", window.Id);
        Assert.Equal("Team · Monthly", window.DisplayName);
        Assert.Equal(100.0, window.RawUsedPercent);
        Assert.Equal(0.0, window.RemainingPercent);
        Assert.Equal(TimeSpan.FromDays(30), window.Duration);
        Assert.Equal(QuotaWindowStatus.Exhausted, window.Status);
    }

    [Fact]
    public void Normalize_MissingPercentage_EmitsNoQuota_NeverFabricates100Percent()
    {
        var result = new GrokBillingResult
        {
            SubscriptionTier = "Custom",
            Config = new GrokBillingConfig
            {
                IsUnifiedBillingUser = true,
                CurrentPeriod = new GrokCurrentPeriod
                {
                    Type = "weekly",
                    End = "2026-09-02T00:00:00Z"
                },
                CreditUsagePercent = null, // Missing!
                Used = null,
                MonthlyLimit = null
            }
        };

        var snapshot = GrokUsageNormalizer.Normalize(result);

        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Equal("No finite quota returned by Grok", snapshot.StatusMessage);
        Assert.Empty(snapshot.Windows);
    }

    [Fact]
    public void Normalize_UnknownPeriodType_EmitsNoGuessedQuota()
    {
        var result = new GrokBillingResult
        {
            SubscriptionTier = "Pro",
            Config = new GrokBillingConfig
            {
                CurrentPeriod = new GrokCurrentPeriod
                {
                    Type = "UNKNOWN_CUSTOM_FUTURE_PERIOD_TYPE",
                    End = "2026-09-15T00:00:00Z"
                },
                CreditUsagePercent = 30.0
            }
        };

        var snapshot = GrokUsageNormalizer.Normalize(result);

        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Equal("Unrecognized billing period from Grok", snapshot.StatusMessage);
        Assert.Empty(snapshot.Windows);
    }

    [Fact]
    public void Normalize_BiweeklyUnknownPeriod_EmitsNoQuotaRow()
    {
        var result = new GrokBillingResult
        {
            SubscriptionTier = "Pro",
            Config = new GrokBillingConfig
            {
                CurrentPeriod = new GrokCurrentPeriod
                {
                    Type = "BIWEEKLY", // Contains "WEEKLY" but is NOT weekly
                    End = "2026-09-15T00:00:00Z"
                },
                CreditUsagePercent = 30.0
            }
        };

        var snapshot = GrokUsageNormalizer.Normalize(result);

        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Equal("Unrecognized billing period from Grok", snapshot.StatusMessage);
        Assert.Empty(snapshot.Windows);
    }

    [Fact]
    public void Normalize_RollingMonthlyUnknownPeriod_EmitsNoQuotaRow()
    {
        var result = new GrokBillingResult
        {
            SubscriptionTier = "Pro",
            Config = new GrokBillingConfig
            {
                CurrentPeriod = new GrokCurrentPeriod
                {
                    Type = "SOME_FUTURE_MONTHLY_ROLLING_TYPE", // Contains "MONTHLY" but is not standard monthly
                    End = "2026-09-15T00:00:00Z"
                },
                CreditUsagePercent = 30.0
            }
        };

        var snapshot = GrokUsageNormalizer.Normalize(result);

        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Equal("Unrecognized billing period from Grok", snapshot.StatusMessage);
        Assert.Empty(snapshot.Windows);
    }

    [Fact]
    public void Normalize_LegacyBuildSpecificBilling_NormalizesCorrectly()
    {
        var result = new GrokBillingResult
        {
            SubscriptionTier = "Enterprise",
            Config = new GrokBillingConfig
            {
                IsUnifiedBillingUser = false,
                CurrentPeriod = new GrokCurrentPeriod
                {
                    Type = "USAGE_PERIOD_TYPE_MONTHLY"
                },
                Used = new GrokNumericVal { Val = 50 },
                MonthlyLimit = new GrokNumericVal { Val = 200 },
                BillingPeriodEnd = "2026-10-01T00:00:00Z"
            }
        };

        var snapshot = GrokUsageNormalizer.Normalize(result);

        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Single(snapshot.Windows);

        var window = snapshot.Windows[0];
        Assert.Equal("build-monthly", window.Id);
        Assert.Equal("Build · Monthly", window.DisplayName);
        Assert.Equal(25.0, window.RawUsedPercent);
        Assert.Equal(75.0, window.RemainingPercent);
        Assert.Equal(TimeSpan.FromDays(30), window.Duration);
    }

    [Fact]
    public void Normalize_FreeTierWithoutFiniteQuota_ReturnsUnavailableWithPlanAndNoWindows()
    {
        var result = new GrokBillingResult
        {
            SubscriptionTier = "Free",
            Config = new GrokBillingConfig
            {
                IsUnifiedBillingUser = true,
                CurrentPeriod = new GrokCurrentPeriod
                {
                    Type = "USAGE_PERIOD_TYPE_WEEKLY",
                    Start = "2026-08-26T01:00:00+00:00",
                    End = "2026-09-02T01:00:00+00:00"
                },
                BillingPeriodStart = "2026-08-26T01:00:00+00:00",
                BillingPeriodEnd = "2026-09-02T01:00:00+00:00",
                CreditUsagePercent = null,
                Used = null,
                MonthlyLimit = null
            }
        };

        var snapshot = GrokUsageNormalizer.Normalize(result);

        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Equal("No finite quota returned by Grok", snapshot.StatusMessage);
        Assert.Equal("Free", snapshot.AccountPlan);
        Assert.Empty(snapshot.Windows);
    }

    [Fact]
    public void Normalize_Proto3OmittedUsage_WithVerifiedZeroWrappers_ReturnsFullQuota()
    {
        var snapshot = GrokUsageNormalizer.NormalizeUsageJson(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "grok_proto3_zero.json")));

        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Equal("SuperGrok", snapshot.AccountPlan);
        Assert.Equal("SuperGrok", snapshot.ProviderDisplayName);
        Assert.Null(snapshot.PrepaidBalanceLabel);
        var window = Assert.Single(snapshot.Windows);
        Assert.Equal("SuperGrok · Weekly", window.DisplayName);
        Assert.Equal(0.0, window.RawUsedPercent);
        Assert.Equal(100.0, window.RemainingPercent);
    }

    [Fact]
    public void Normalize_Proto3OmittedUsage_WithMissingWrapperOrInvalidTimeline_FailsClosed()
    {
        var config = new GrokBillingConfig
        {
            IsUnifiedBillingUser = true,
            CurrentPeriod = new GrokCurrentPeriod
            {
                Type = "USAGE_PERIOD_TYPE_WEEKLY",
                Start = "2026-09-02T00:00:00Z",
                End = "2026-09-01T00:00:00Z"
            }
        };
        var noWrapper = GrokUsageNormalizer.Normalize(new GrokBillingResult { Config = config });
        Assert.Equal(ProviderStatus.Unavailable, noWrapper.Status);
        Assert.Empty(noWrapper.Windows);

        config.OnDemandCap = new GrokNumericVal { Val = 0 };
        var reversedTimeline = GrokUsageNormalizer.Normalize(new GrokBillingResult { Config = config });
        Assert.Equal(ProviderStatus.Unavailable, reversedTimeline.Status);
        Assert.Empty(reversedTimeline.Windows);
    }

    [Theory]
    [InlineData("USAGE_PERIOD_TYPE_WEEKLY", "Weekly")]
    [InlineData("USAGE_PERIOD_TYPE_MONTHLY", "Monthly")]
    public void ExplicitUsageWinsAndIncompleteOrNonzeroBillingCannotImplyFullQuota(string type, string period)
    {
        var result = new GrokBillingResult { SubscriptionTier = "SuperGrok", Config = new()
        {
            IsUnifiedBillingUser = true,
            CurrentPeriod = new() { Type = type, Start = "2026-01-01T00:00:00Z", End = "2026-02-01T00:00:00Z" },
            OnDemandCap = new() { Val = 0 }, OnDemandUsed = new() { Val = 0 }
        }};
        Assert.Equal(ProviderStatus.Unavailable, GrokUsageNormalizer.Normalize(result).Status);
        result.Config.PrepaidBalance = new() { Val = 0 };
        Assert.Equal(100, Assert.Single(GrokUsageNormalizer.Normalize(result).Windows).RemainingPercent);
        result.Config.PrepaidBalance.Val = 3.5;
        var walletOnly = GrokUsageNormalizer.Normalize(result);
        Assert.Equal(ProviderStatus.Unavailable, walletOnly.Status);
        Assert.Empty(walletOnly.Windows);
        Assert.Equal("3.5 credits", walletOnly.PrepaidBalanceLabel);
        result.Config.CreditUsagePercent = 1;
        var snapshot = GrokUsageNormalizer.Normalize(result);
        Assert.Equal(99, Assert.Single(snapshot.Windows).RemainingPercent);
        Assert.Equal($"SuperGrok · {period}", snapshot.Windows[0].DisplayName);
        Assert.Equal("3.5 credits", snapshot.PrepaidBalanceLabel);
    }

    [Fact]
    public void NormalizeUsageJson_WithMalformedJson_FailsClosed()
    {
        var snapshot = GrokUsageNormalizer.NormalizeUsageJson("{not json");

        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Empty(snapshot.Windows);
    }
}
