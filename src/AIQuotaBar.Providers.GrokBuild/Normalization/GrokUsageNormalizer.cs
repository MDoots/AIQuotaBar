namespace AIQuotaBar.Providers.GrokBuild.Normalization;

using System.Globalization;
using System.Text.Json;
using AIQuotaBar.Core.Models;
using AIQuotaBar.Providers.GrokBuild.Protocol;

public static class GrokUsageNormalizer
{
    public const string ProviderIdentifier = "grok-build";
    public const string ProviderName = "SuperGrok";

    /// <summary>Parses a local `grok usage --json` payload without starting or discovering a provider process.</summary>
    public static ProviderSnapshot NormalizeUsageJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Normalize(null);
        }

        try
        {
            var result = JsonSerializer.Deserialize<GrokBillingResult>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            return Normalize(result);
        }
        catch (JsonException)
        {
            return Normalize(null);
        }
    }

    public static ProviderSnapshot Normalize(GrokBillingResult? billingResult)
    {
        var plan = FormatPlanType(billingResult?.EffectiveTier);

        if (billingResult?.Config == null)
        {
            return new ProviderSnapshot(
                providerId: ProviderIdentifier,
                providerDisplayName: ProviderName,
                status: ProviderStatus.Unavailable,
                statusMessage: "No billing data returned by Grok",
                accountPlan: plan);
        }

        var config = billingResult.Config;
        var prepaidBalance = config.PrepaidBalance?.Val;
        var prepaidBalanceLabel = prepaidBalance is > 0
            ? $"{prepaidBalance.Value.ToString("0.##", CultureInfo.InvariantCulture)} credits"
            : null;

        var usedPercent = CalculateUsedPercent(config);
        if (!usedPercent.HasValue)
        {
            // Missing creditUsagePercent and missing legacy used/monthlyLimit: do NOT fabricate a 0% used / 100% remaining quota!
            return new ProviderSnapshot(
                providerId: ProviderIdentifier,
                providerDisplayName: ProviderName,
                status: ProviderStatus.Unavailable,
                statusMessage: "No finite quota returned by Grok",
                accountPlan: plan,
                prepaidBalanceLabel: prepaidBalanceLabel);
        }

        var periodDetails = ResolvePeriodDetails(config, billingResult?.EffectiveTier);
        if (periodDetails == null)
        {
            // Unknown or missing period type: do not guess weekly/monthly
            return new ProviderSnapshot(
                providerId: ProviderIdentifier,
                providerDisplayName: ProviderName,
                status: ProviderStatus.Unavailable,
                statusMessage: "Unrecognized billing period from Grok",
                accountPlan: plan,
                prepaidBalanceLabel: prepaidBalanceLabel);
        }

        var (windowId, windowDisplayName, duration) = periodDetails.Value;

        DateTimeOffset? resetsAt = ParseDateTimeOffset(config.CurrentPeriod?.End)
            ?? ParseDateTimeOffset(config.BillingPeriodEnd);

        var rawUsedPercent = usedPercent.Value;
        var status = rawUsedPercent >= 100.0
            ? QuotaWindowStatus.Exhausted
            : QuotaWindowStatus.Active;

        var window = new QuotaWindow(
            id: windowId,
            displayName: windowDisplayName,
            rawUsedPercent: rawUsedPercent,
            duration: duration,
            resetsAt: resetsAt,
            status: status);

        return new ProviderSnapshot(
            providerId: ProviderIdentifier,
            providerDisplayName: ProviderName,
            status: ProviderStatus.Available,
            statusMessage: null,
            accountPlan: plan,
            windows: new[] { window },
            prepaidBalanceLabel: prepaidBalanceLabel);
    }

    public static double? CalculateUsedPercent(GrokBillingConfig config)
    {
        if (config.CreditUsagePercent.HasValue)
        {
            return Math.Clamp(config.CreditUsagePercent.Value, 0.0, 100.0);
        }

        if (config.Used?.Val.HasValue == true && config.MonthlyLimit?.Val.HasValue == true && config.MonthlyLimit.Val.Value > 0)
        {
            var pct = (config.Used.Val.Value / config.MonthlyLimit.Val.Value) * 100.0;
            return Math.Clamp(pct, 0.0, 100.0);
        }

        if (HasVerifiedProto3ZeroUsage(config))
        {
            return 0.0;
        }

        return null;
    }

    private static bool HasVerifiedProto3ZeroUsage(GrokBillingConfig config)
    {
        if (config.IsUnifiedBillingUser != true ||
            config.CurrentPeriod == null ||
            !IsRecognizedPeriod(config.CurrentPeriod.Type) ||
            !TryParseOrderedPeriod(config.CurrentPeriod.Start, config.CurrentPeriod.End, out _, out _))
        {
            return false;
        }

        // Only the observed all-zero envelope distinguishes proto3's omitted default
        // from an incomplete billing response that happens to contain a balance.
        return config.OnDemandCap?.Val == 0 && config.OnDemandUsed?.Val == 0 && config.PrepaidBalance?.Val == 0;
    }

    public static (string WindowId, string DisplayName, TimeSpan? Duration)? ResolvePeriodDetails(GrokBillingConfig config, string? effectiveTier = null)
    {
        var isUnified = config.IsUnifiedBillingUser ?? false;
        var tierLabel = isUnified && !string.IsNullOrWhiteSpace(effectiveTier) &&
                        !string.Equals(effectiveTier.Trim(), "Free", StringComparison.OrdinalIgnoreCase)
            ? effectiveTier.Trim()
            : "Grok";
        var rawType = config.CurrentPeriod?.Type?.Trim();

        if (!string.IsNullOrWhiteSpace(rawType))
        {
            if (string.Equals(rawType, "weekly", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rawType, "USAGE_PERIOD_TYPE_WEEKLY", StringComparison.OrdinalIgnoreCase))
            {
                var id = isUnified ? "shared-weekly" : "build-weekly";
                var name = isUnified ? $"{tierLabel} · Weekly" : "Build · Weekly";
                return (id, name, TimeSpan.FromDays(7));
            }

            if (string.Equals(rawType, "monthly", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rawType, "USAGE_PERIOD_TYPE_MONTHLY", StringComparison.OrdinalIgnoreCase))
            {
                var id = isUnified ? "shared-monthly" : "build-monthly";
                var name = isUnified ? $"{tierLabel} · Monthly" : "Build · Monthly";
                return (id, name, TimeSpan.FromDays(30));
            }

            // Unknown rawType (e.g. BIWEEKLY or unknown rolling period) -> Do not guess!
            return null;
        }

        // Legacy Build billing fallback only if monthly limit and billing period are clearly present
        if (config.MonthlyLimit?.Val.HasValue == true && config.MonthlyLimit.Val.Value > 0 && !string.IsNullOrWhiteSpace(config.BillingPeriodStart))
        {
            return ("build-monthly", "Build · Monthly", TimeSpan.FromDays(30));
        }

        return null;
    }

    private static bool IsRecognizedPeriod(string? periodType) =>
        string.Equals(periodType?.Trim(), "USAGE_PERIOD_TYPE_WEEKLY", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(periodType?.Trim(), "USAGE_PERIOD_TYPE_MONTHLY", StringComparison.OrdinalIgnoreCase);

    private static bool TryParseOrderedPeriod(string? start, string? end, out DateTimeOffset parsedStart, out DateTimeOffset parsedEnd)
    {
        parsedStart = default;
        parsedEnd = default;
        return DateTimeOffset.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsedStart) &&
               DateTimeOffset.TryParse(end, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsedEnd) &&
               parsedStart < parsedEnd;
    }

    private static DateTimeOffset? ParseDateTimeOffset(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
        {
            return dto;
        }

        if (DateTimeOffset.TryParse(text, out var fallbackDto))
        {
            return fallbackDto;
        }

        return null;
    }

    private static string? FormatPlanType(string? planType)
    {
        if (string.IsNullOrWhiteSpace(planType))
        {
            return null;
        }

        return planType.Trim();
    }
}
