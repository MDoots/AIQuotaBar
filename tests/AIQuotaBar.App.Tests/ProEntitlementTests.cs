using AIQuotaBar.App.Monetization;

namespace AIQuotaBar.App.Tests;

public class ProEntitlementTests
{
    private sealed class FakeStore : IStoreAdapter
    {
        public bool Owned;
        public bool LicenseFails;
        public bool CatalogFails;
        public ProPurchaseOutcome Outcome;
        public int Queries;
        public IntPtr Owner;
        public Task<bool> OwnsAsync(string id, CancellationToken ct)
        {
            Queries++;
            if (LicenseFails) throw new InvalidOperationException();
            return Task.FromResult(Owned);
        }
        public Task<string?> PriceAsync(string id, CancellationToken ct) =>
            CatalogFails ? throw new InvalidOperationException() : Task.FromResult<string?>("£6.49");
        public Task<ProPurchaseOutcome> PurchaseAsync(string id, IntPtr owner, CancellationToken ct)
        {
            Owner = owner;
            return Task.FromResult(Outcome);
        }
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData(null, false)]
    [InlineData("true", false)]
    [InlineData("0", false)]
    public async Task OnlyExplicitUnpackagedOverrideUnlocks(string? value, bool expected)
    {
        var service = ProEntitlements.Create(false, () => value);
        Assert.Equal(expected, service.IsPro);
        Assert.Equal(ProPurchaseOutcome.NotPackaged, await service.PurchaseProAsync(123));
    }

    [Fact]
    public async Task PackagedPlaceholderIgnoresEnvironmentAndAvoidsStore()
    {
        var service = ProEntitlements.Create(true, () => throw new Exception("Packaged override was read."));
        Assert.Equal(ProEntitlementStatus.Free, await service.RefreshEntitlementAsync());
        Assert.False(service.IsPro);
        Assert.False(service.ProductInfo.IsStoreAvailable);
        Assert.Equal(ProPurchaseOutcome.StoreUnavailable, await service.PurchaseProAsync(123));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(5, false)]
    public async Task PurchaseTransitionsUseOwnerAndEmitOnlyOnChange(int outcome, bool expected)
    {
        var store = new FakeStore { Outcome = (ProPurchaseOutcome)outcome };
        IProEntitlementService service = new StoreProEntitlementService(store, "fixture-product");
        List<ProEntitlementStatus> changes = [];
        service.EntitlementChanged += changes.Add;
        await service.RefreshEntitlementAsync();
        Assert.Equal("£6.49", service.ProductInfo.DisplayPrice);
        Assert.Equal(store.Outcome, await service.PurchaseProAsync(123));
        Assert.Equal((IntPtr)123, store.Owner);
        Assert.Equal(expected, service.IsPro);
        Assert.Equal(expected ? 2 : 1, changes.Count);
    }

    [Theory]
    [InlineData("product/sku", "", true, true)]
    [InlineData("other/sku", "aiquotabar_pro_lifetime", true, true)]
    [InlineData("product/sku", "aiquotabar_pro_lifetime", false, false)]
    [InlineData("product-other/sku", "", true, false)]
    [InlineData(null, null, true, false)]
    public void NativeLicenseRequiresActiveMatchingProductOrOffer(string? sku, string? token, bool active, bool expected)
    {
        Assert.Equal(expected, WindowsStoreAdapter.MatchesActiveLicense("product", sku, token, active));
    }

    [Fact]
    public async Task RestoreRequeriesLicenseEvenWhenCatalogIsOffline()
    {
        var store = new FakeStore { Owned = true, CatalogFails = true };
        IProEntitlementService service = new StoreProEntitlementService(store, "fixture-product");
        Assert.Equal(ProEntitlementStatus.Pro, await service.RestorePurchaseAsync());
        Assert.False(service.ProductInfo.IsStoreAvailable);
        store.Owned = false;
        Assert.Equal(ProEntitlementStatus.Free, await service.RestorePurchaseAsync());
        store.LicenseFails = true;
        Assert.Equal(ProEntitlementStatus.Unknown, await service.RestorePurchaseAsync());
        Assert.False(service.IsPro);
        Assert.Equal(3, store.Queries);
        Assert.Equal(ProPurchaseOutcome.StoreUnavailable, await service.PurchaseProAsync(IntPtr.Zero));
    }
}
