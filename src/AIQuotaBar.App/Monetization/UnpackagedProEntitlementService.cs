namespace AIQuotaBar.App.Monetization;

internal sealed class UnpackagedProEntitlementService(bool developerMode) : IProEntitlementService
{
    public ProEntitlementStatus Status => developerMode ? ProEntitlementStatus.Pro : ProEntitlementStatus.Free;
    public ProProductInfo ProductInfo { get; } = new("One-time upgrade", false, "");
    public event Action<ProEntitlementStatus>? EntitlementChanged { add { } remove { } }
    public Task<ProEntitlementStatus> RefreshEntitlementAsync(CancellationToken ct = default) => Task.FromResult(Status);
    public Task<ProPurchaseOutcome> PurchaseProAsync(IntPtr ownerWindowHandle, CancellationToken ct = default) =>
        Task.FromResult(ProPurchaseOutcome.NotPackaged);
}
