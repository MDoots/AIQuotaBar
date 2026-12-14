using Windows.Services.Store;

namespace AIQuotaBar.App.Monetization;

internal sealed class WindowsStoreAdapter : IStoreAdapter
{
    public async Task<bool> OwnsAsync(string id, CancellationToken ct)
    {
        var license = await StoreContext.GetDefault().GetAppLicenseAsync().AsTask(ct);
        return license.AddOnLicenses.Values.Any(addOn => MatchesActiveLicense(
            id, addOn.SkuStoreId, addOn.InAppOfferToken, addOn.IsActive));
    }

    internal static bool MatchesActiveLicense(string id, string? sku, string? token, bool active) =>
        active && id.Length > 0 &&
        (string.Equals(token, StoreProductConfig.InAppOfferToken, StringComparison.Ordinal) ||
         string.Equals(sku?.Split('/')[0], id, StringComparison.OrdinalIgnoreCase));

    public async Task<string?> PriceAsync(string id, CancellationToken ct)
    {
        var result = await StoreContext.GetDefault().GetStoreProductsAsync(["Durable"], [id]).AsTask(ct);
        return result.ExtendedError == null && result.Products.TryGetValue(id, out var product)
            ? product.Price.FormattedPrice : null;
    }

    public async Task<ProPurchaseOutcome> PurchaseAsync(string id, IntPtr owner, CancellationToken ct)
    {
        var context = StoreContext.GetDefault();
        WinRT.Interop.InitializeWithWindow.Initialize(context, owner);
        var purchase = await context.RequestPurchaseAsync(id).AsTask(ct);
        return purchase.Status switch
        {
            StorePurchaseStatus.Succeeded => ProPurchaseOutcome.Succeeded,
            StorePurchaseStatus.AlreadyPurchased => ProPurchaseOutcome.AlreadyOwned,
            StorePurchaseStatus.NotPurchased => ProPurchaseOutcome.Cancelled,
            StorePurchaseStatus.NetworkError => ProPurchaseOutcome.StoreUnavailable,
            _ => ProPurchaseOutcome.Error
        };
    }
}
