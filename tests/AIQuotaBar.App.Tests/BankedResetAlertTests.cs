using AIQuotaBar.App.Settings;
using AIQuotaBar.App.Tray;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.App.Tests;

public sealed class BankedResetAlertTests
{
    [Fact]
    public void WarningWaitsForThresholdAndUnmuteAndSurvivesEvaluatorRestart()
    {
        var now = DateTimeOffset.UtcNow;
        var credit = new BankedResetCredit("fixture", "Full reset", null, null, "available", now, now.AddHours(50));
        var snapshot = new ProviderSnapshot("codex", "Codex", ProviderStatus.Available) { BankedResets = [credit] };
        var settings = new AppSettings();
        var alerts = new QuotaNotificationEvaluator();
        Assert.Null(alerts.ExpiringCredit([snapshot], now, settings));
        settings.SetMute(AlertMute.OneHour, now.AddHours(2));
        Assert.Null(alerts.ExpiringCredit([snapshot], now.AddHours(2), settings));
        settings.SetMute(AlertMute.Resume, now.AddHours(2));
        Assert.Equal(QuotaNotificationType.BankedResetExpiring, alerts.ExpiringCredit([snapshot], now.AddHours(2), settings)?.Type);
        Assert.Null(new QuotaNotificationEvaluator().ExpiringCredit([snapshot], now.AddHours(3), settings));
        Assert.Null(alerts.ExpiringCredit([snapshot], now.AddHours(50), new AppSettings()));
        Assert.Null(alerts.ExpiringCredit([snapshot], now.AddHours(4), new AppSettings { WarnBeforeBankedResetExpires = false }));
    }
}
