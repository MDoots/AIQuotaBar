namespace AIQuotaBar.App.Tray;

using System.Windows.Forms;

public enum QuotaNotificationType
{
    LowQuota,
    QuotaExhausted,
    VerifiedRecovery,
    Surplus,
    PredictiveDepletion,
    BankedResetExpiring
}

public sealed record QuotaNotification(
    string Title,
    string Message,
    QuotaNotificationType Type,
    ToolTipIcon Icon = ToolTipIcon.Warning);
