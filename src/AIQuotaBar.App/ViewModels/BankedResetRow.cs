using AIQuotaBar.Core.Models;
using AIQuotaBar.Core.Utils;

namespace AIQuotaBar.App.ViewModels;

internal sealed record BankedResetRow(string ProviderId, string Provider, BankedResetCredit Credit, DateTimeOffset Now)
{
    public string Title => Credit.Title;
    public string Granted => Credit.GrantedAt is { } grant ? $"Granted {grant.ToLocalTime():d MMM yyyy}" : "";
    public string Expiry => Credit.ExpiresAt is { } end
        ? $"Expires in {CountdownFormatter.FormatDuration(end - Now)} · {end.ToLocalTime():ddd d MMM yyyy, HH:mm}"
        : "Expiry not reported";
    public bool UseSoon => Credit.ExpiresAt - Now <= TimeSpan.FromHours(72);
    public bool HasLifetime => Credit.GrantedAt is { } start && Credit.ExpiresAt > start;
    public double LifetimeRemaining => HasLifetime
        ? Math.Clamp(100 * (Credit.ExpiresAt!.Value - Now).TotalSeconds /
            (Credit.ExpiresAt.Value - Credit.GrantedAt!.Value).TotalSeconds, 0, 100) : 0;
}
