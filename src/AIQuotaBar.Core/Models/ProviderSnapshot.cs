namespace AIQuotaBar.Core.Models;

public sealed record ProviderSnapshot
{
    public string ProviderId { get; init; }
    public string ProviderDisplayName { get; init; }
    public ProviderStatus Status { get; init; }
    public string? StatusMessage { get; init; }
    public string? AccountPlan { get; init; }
    // Opaque, process-local generation supplied only from official account status.
    // Never an account name, identifier or credential; never persisted by the app.
    public string? AccountScope { get; init; }
    public DateTimeOffset Timestamp { get; init; }
    public IReadOnlyList<QuotaWindow> Windows { get; init; }
    public IReadOnlyList<BankedResetCredit> BankedResets { get; init; }
    public int? ReportedAvailableBankedResets { get; init; }
    public string? PrepaidBalanceLabel { get; init; }

    public ProviderSnapshot(
        string providerId,
        string providerDisplayName,
        ProviderStatus status,
        string? statusMessage = null,
        string? accountPlan = null,
        DateTimeOffset? timestamp = null,
        IReadOnlyList<QuotaWindow>? windows = null,
        IReadOnlyList<BankedResetCredit>? bankedResets = null,
        int? reportedAvailableBankedResets = null,
        string? prepaidBalanceLabel = null)
    {
        ProviderId = providerId ?? string.Empty;
        ProviderDisplayName = providerDisplayName ?? string.Empty;
        Status = status;
        StatusMessage = statusMessage;
        AccountPlan = accountPlan;
        Timestamp = timestamp ?? DateTimeOffset.UtcNow;
        Windows = windows ?? Array.Empty<QuotaWindow>();
        BankedResets = bankedResets ?? Array.Empty<BankedResetCredit>();
        ReportedAvailableBankedResets = reportedAvailableBankedResets;
        PrepaidBalanceLabel = prepaidBalanceLabel;
    }

    public int AvailableBankedResetCount(DateTimeOffset now)
    {
        if (!ReportedAvailableBankedResets.HasValue)
        {
            return BankedResets.Count(credit => credit.IsAvailable(now));
        }

        var expiredSinceObservation = BankedResets.Count(credit =>
            string.Equals(credit.Status, "available", StringComparison.OrdinalIgnoreCase)
            && credit.ExpiresAt is { } expiresAt
            && expiresAt > Timestamp
            && expiresAt <= now);

        return Math.Max(0, ReportedAvailableBankedResets.Value - expiredSinceObservation);
    }
}
