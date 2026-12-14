namespace AIQuotaBar.Core.Models;

public sealed record BankedResetCredit(
    string Id,
    string Title,
    string? Description,
    string? ResetType,
    string Status,
    DateTimeOffset? GrantedAt,
    DateTimeOffset? ExpiresAt)
{
    public bool IsAvailable(DateTimeOffset now) =>
        string.Equals(Status, "available", StringComparison.OrdinalIgnoreCase)
        && (ExpiresAt is null || ExpiresAt > now);
}
