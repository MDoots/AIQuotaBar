namespace AIQuotaBar.Core.Analytics;

public sealed record SessionDeltaRow(string ProviderId, string ProviderName, string WindowId, string WindowName,
    double DeltaPercent, double? BurnPerHour, bool ResetOccurredDuringSession) { public bool HasObservationGap { get; init; } }
