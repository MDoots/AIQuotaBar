namespace AIQuotaBar.App.Monetization;

internal enum ProEntitlementStatus { Free, Pro, Unknown }
internal enum ProPurchaseOutcome { Succeeded, AlreadyOwned, Cancelled, StoreUnavailable, NotPackaged, Error }
internal sealed record ProProductInfo(string DisplayPrice, bool IsStoreAvailable, string StoreId);

internal interface IProEntitlementService
{
    ProEntitlementStatus Status { get; }
    bool IsPro => Status == ProEntitlementStatus.Pro;
    ProProductInfo ProductInfo { get; }
    event Action<ProEntitlementStatus>? EntitlementChanged;
    Task<ProEntitlementStatus> RefreshEntitlementAsync(CancellationToken ct = default);
    Task<ProPurchaseOutcome> PurchaseProAsync(IntPtr ownerWindowHandle, CancellationToken ct = default);
    Task<ProEntitlementStatus> RestorePurchaseAsync(CancellationToken ct = default) => RefreshEntitlementAsync(ct);
}

internal static class ProEntitlements
{
    internal static IProEntitlementService ForCurrentProcess()
    {
#if AIQUOTABAR_STORE
        return new StoreProEntitlementService(new WindowsStoreAdapter(), StoreProductConfig.ProAddOnStoreId);
#else
        return Create(Platform.PackageIdentity.IsPackaged, () => Environment.GetEnvironmentVariable("AIQUOTABAR_DEV_PRO"));
#endif
    }

#if !AIQUOTABAR_STORE
    internal static IProEntitlementService Create(bool packaged, Func<string?> readDeveloperOverride) =>
        packaged ? new StoreProEntitlementService(new WindowsStoreAdapter(), StoreProductConfig.ProAddOnStoreId)
            : new UnpackagedProEntitlementService(readDeveloperOverride() == "1");
#endif
}
