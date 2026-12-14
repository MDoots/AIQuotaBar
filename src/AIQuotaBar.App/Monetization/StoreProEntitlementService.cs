namespace AIQuotaBar.App.Monetization;

internal interface IStoreAdapter
{
    Task<bool> OwnsAsync(string id, CancellationToken ct);
    Task<string?> PriceAsync(string id, CancellationToken ct);
    Task<ProPurchaseOutcome> PurchaseAsync(string id, IntPtr owner, CancellationToken ct);
}

internal sealed class StoreProEntitlementService(IStoreAdapter store, string id) : IProEntitlementService
{
    private readonly SemaphoreSlim _gate = new(1);
    public ProEntitlementStatus Status { get; private set; } = ProEntitlementStatus.Unknown;
    public ProProductInfo ProductInfo { get; private set; } = new("One-time upgrade", false, id);
    public event Action<ProEntitlementStatus>? EntitlementChanged;

    private void SetStatus(ProEntitlementStatus status)
    {
        if (status == Status) return;
        Status = status;
        EntitlementChanged?.Invoke(status);
    }

    public async Task<ProEntitlementStatus> RefreshEntitlementAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (string.IsNullOrEmpty(id))
            {
                SetStatus(ProEntitlementStatus.Free);
                return Status;
            }
            // GetAppLicenseAsync uses the licence maintained by Windows, including its offline cache.
            try { SetStatus(await store.OwnsAsync(id, ct) ? ProEntitlementStatus.Pro : ProEntitlementStatus.Free); }
            catch (Exception ex) when (ex is not OperationCanceledException) { SetStatus(ProEntitlementStatus.Unknown); }

            string? price = null;
            try { price = await store.PriceAsync(id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
            ProductInfo = new(price ?? "One-time upgrade", price != null, id);
            return Status;
        }
        finally { _gate.Release(); }
    }

    public async Task<ProPurchaseOutcome> PurchaseProAsync(IntPtr ownerWindowHandle, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(id) || ownerWindowHandle == IntPtr.Zero) return ProPurchaseOutcome.StoreUnavailable;
        await _gate.WaitAsync(ct);
        try
        {
            var result = await store.PurchaseAsync(id, ownerWindowHandle, ct);
            if (result is ProPurchaseOutcome.Succeeded or ProPurchaseOutcome.AlreadyOwned)
                SetStatus(ProEntitlementStatus.Pro);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return ProPurchaseOutcome.Error; }
        finally { _gate.Release(); }
    }
}
