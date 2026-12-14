namespace AIQuotaBar.Providers.Codex.Normalization;

using System.Globalization;
using System.Text.Json;
using AIQuotaBar.Core.Models;
using AIQuotaBar.Core.Utils;
using AIQuotaBar.Providers.Codex.Protocol;

public static class CodexUsageNormalizer
{
    public static ProviderSnapshot Normalize(
        CodexRateLimitsResult? rateLimitsResult,
        CodexAccountResult? accountResult = null,
        DateTimeOffset? observedAt = null)
    {
        var observationTime = observedAt ?? DateTimeOffset.UtcNow;
        var plan = FormatPlanType(accountResult?.Account?.PlanType ?? rateLimitsResult?.RateLimits?.PlanType);

        if (rateLimitsResult == null)
        {
            if (accountResult?.RequiresOpenaiAuth == true && accountResult.Account == null)
            {
                return new ProviderSnapshot(
                    providerId: "codex",
                    providerDisplayName: "OpenAI Codex",
                    status: ProviderStatus.Unauthenticated,
                    statusMessage: "Codex account requires login",
                    accountPlan: plan,
                    timestamp: observationTime);
            }

            return new ProviderSnapshot(
                providerId: "codex",
                providerDisplayName: "OpenAI Codex",
                status: ProviderStatus.Unavailable,
                statusMessage: "No rate limit data returned",
                accountPlan: plan,
                timestamp: observationTime);
        }

        var windows = new List<QuotaWindow>();

        // A populated dictionary is authoritative. It contains the per-pool view and
        // must not be supplemented with an older aggregate snapshot.
        if (rateLimitsResult.RateLimitsByLimitId is { Count: > 0 } byLimitId)
        {
            foreach (var entry in byLimitId.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                var limitId = string.IsNullOrWhiteSpace(entry.Key) ? "limit" : entry.Key.Trim();
                var snapshot = entry.Value;
                if (snapshot is null)
                {
                    continue;
                }

                var poolLabel = string.IsNullOrWhiteSpace(snapshot.LimitName) ? limitId : snapshot.LimitName;
                AddWindow(windows, $"{limitId}_primary", snapshot.Primary, poolLabel, "Primary");
                AddWindow(windows, $"{limitId}_secondary", snapshot.Secondary, poolLabel, "Secondary");
            }
        }
        else if (rateLimitsResult.RateLimits is { } mainSnapshot)
        {
            // Legacy responses have only one pool, so retain the stable historic IDs.
            AddWindow(windows, "primary", mainSnapshot.Primary, null, "Primary Window");
            AddWindow(windows, "secondary", mainSnapshot.Secondary, null, "Secondary Window");
        }

        var resetCredits = rateLimitsResult.RateLimitResetCredits
            ?? rateLimitsResult.RateLimits?.RateLimitResetCredits
            ?? rateLimitsResult.RateLimitsByLimitId?.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Value?.RateLimitResetCredits).FirstOrDefault(credits => credits is not null);
        var credits = rateLimitsResult.Credits
            ?? rateLimitsResult.RateLimits?.Credits
            ?? rateLimitsResult.RateLimitsByLimitId?.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Value?.Credits).FirstOrDefault(info => info is not null);
        var bankedResets = NormalizeBankedResets(resetCredits, observationTime);
        var balanceLabel = FormatPositiveBalance(credits?.Balance);

        var hasCredits = (resetCredits?.AvailableCount ?? bankedResets.Count) > 0 || balanceLabel != null;
        var status = windows.Count > 0 || hasCredits ? ProviderStatus.Available : ProviderStatus.Unavailable;
        var statusMessage = windows.Count > 0 ? null : "No active quota windows returned by Codex";

        return new ProviderSnapshot(
            providerId: "codex",
            providerDisplayName: "OpenAI Codex",
            status: status,
            statusMessage: statusMessage,
            accountPlan: plan,
            timestamp: observationTime,
            windows: windows,
            bankedResets: bankedResets,
            reportedAvailableBankedResets: resetCredits?.AvailableCount is { } count ? Math.Max(0, count) : null,
            prepaidBalanceLabel: balanceLabel);
    }

    private static IReadOnlyList<BankedResetCredit> NormalizeBankedResets(
        CodexResetCreditsResult? resetCredits,
        DateTimeOffset observedAt)
    {
        if (resetCredits?.Credits is not { Count: > 0 } credits)
        {
            return Array.Empty<BankedResetCredit>();
        }

        return credits
            .Where(credit => credit is not null
                && !string.IsNullOrWhiteSpace(credit.Id)
                && !string.IsNullOrWhiteSpace(credit.Title)
                && !string.IsNullOrWhiteSpace(credit.Status))
            .Select(credit => new BankedResetCredit(
                Id: credit.Id!,
                Title: credit.Title!,
                Description: credit.Description,
                ResetType: credit.ResetType,
                Status: credit.Status!,
                GrantedAt: ParseUnixTime(credit.GrantedAt),
                ExpiresAt: ParseUnixTime(credit.ExpiresAt)))
            .Where(credit => credit.IsAvailable(observedAt))
            .DistinctBy(credit => credit.Id, StringComparer.Ordinal)
            .OrderBy(credit => credit.ExpiresAt ?? DateTimeOffset.MaxValue)
            .ThenBy(credit => credit.Id, StringComparer.Ordinal)
            .ToArray();
    }

    private static DateTimeOffset? ParseUnixTime(long? timestamp)
    {
        if (timestamp is not { } seconds)
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string? FormatPositiveBalance(JsonElement? balance)
    {
        if (balance is not { } value)
        {
            return null;
        }

        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };

        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0)
        {
            return null;
        }

        return $"{amount.ToString("0.##", CultureInfo.InvariantCulture)} credits";
    }

    private static void AddWindow(
        List<QuotaWindow> windows,
        string id,
        CodexRateLimitWindow? window,
        string? limitName,
        string roleLabel)
    {
        if (window != null)
        {
            if (!window.UsedPercent.HasValue)
            {
                return;
            }

            windows.Add(CreateQuotaWindow(id, window, limitName, roleLabel));
        }
    }

    private static QuotaWindow CreateQuotaWindow(
        string id,
        CodexRateLimitWindow window,
        string? limitName,
        string roleLabel)
    {
        var rawUsedPercent = Math.Clamp(window.UsedPercent!.Value, 0, 100);
        var duration = DurationFormatter.ToTimeSpan(window.WindowDurationMins);
        var durationLabel = DurationFormatter.FormatWindowName(window.WindowDurationMins, roleLabel);
        var displayName = string.IsNullOrWhiteSpace(limitName)
            ? durationLabel
            : $"{limitName.Trim()} · {durationLabel}";

        DateTimeOffset? resetsAt = window.ResetsAt is > 0 ? ParseUnixTime(window.ResetsAt) : null;
        var status = rawUsedPercent >= 100
            ? QuotaWindowStatus.Exhausted
            : QuotaWindowStatus.Active;

        return new QuotaWindow(
            id: id,
            displayName: displayName,
            rawUsedPercent: rawUsedPercent,
            duration: duration,
            resetsAt: resetsAt,
            status: status);
    }

    private static string? FormatPlanType(string? planType)
    {
        if (string.IsNullOrWhiteSpace(planType))
        {
            return null;
        }

        return planType.Trim().ToLowerInvariant() switch
        {
            "plus" => "ChatGPT Plus",
            "pro" => "ChatGPT Pro",
            "prolite" => "ChatGPT Pro Lite",
            "team" => "ChatGPT Team",
            "business" => "ChatGPT Business",
            "enterprise" => "ChatGPT Enterprise",
            "edu" => "ChatGPT Edu",
            "free" => "ChatGPT Free",
            "go" => "ChatGPT Go",
            _ => char.ToUpperInvariant(planType[0]) + planType[1..]
        };
    }
}
