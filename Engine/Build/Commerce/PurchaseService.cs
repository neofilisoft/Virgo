namespace Virgo.Commerce;

public enum StoreKind { Steam, GooglePlay, AppStore, VirgoMarketplace }
public enum ProductKind { Consumable, NonConsumable, Subscription }
public enum PurchaseState { Purchased, Pending, Cancelled, Failed, Unavailable }
public enum RestoreState { Restored, NothingToRestore, Unavailable, Failed }

public sealed record StoreProduct(string Id, string Title, string CurrencyCode, decimal Price, ProductKind Kind, string? Description = null);
public sealed record PurchaseResult(PurchaseState State, string ProductId, string? TransactionId = null, string? ErrorCode = null, string? Message = null);
public sealed record RestoreResult(RestoreState State, IReadOnlyList<string> ProductIds, string? Message = null);
public sealed record StoreCapabilities(bool CanPurchase, bool CanRestore, bool RequiresNativeBridge, bool RequiresServerReceiptVerification);

/// <summary>Low-level adapter implemented by a platform SDK or a trusted marketplace service.</summary>
public interface IPurchaseProvider
{
    StoreKind Store { get; }
    StoreCapabilities Capabilities { get; }
    Task<IReadOnlyList<StoreProduct>> GetProductsAsync(CancellationToken cancellationToken = default);
    Task<PurchaseResult> PurchaseAsync(string productId, CancellationToken cancellationToken = default);
    Task<RestoreResult> RestoreAsync(CancellationToken cancellationToken = default);
    Task<bool> VerifyReceiptAsync(PurchaseResult purchase, CancellationToken cancellationToken = default);
}

/// <summary>Application-facing API. Provider adapters own OS/store SDK integration; games receive normalized results.</summary>
public sealed class PurchaseService
{
    private readonly Dictionary<StoreKind, IPurchaseProvider> _providers = [];

    public PurchaseService(IEnumerable<IPurchaseProvider>? providers = null)
    {
        if (providers is null) return;
        foreach (var provider in providers) Register(provider);
    }

    public void Register(IPurchaseProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _providers[provider.Store] = provider;
    }

    public bool IsAvailable(StoreKind store) => _providers.TryGetValue(store, out var provider) && provider.Capabilities.CanPurchase;
    public StoreCapabilities? GetCapabilities(StoreKind store) => _providers.TryGetValue(store, out var provider) ? provider.Capabilities : null;

    public Task<IReadOnlyList<StoreProduct>> GetProductsAsync(StoreKind store, CancellationToken cancellationToken = default) =>
        GetProvider(store).GetProductsAsync(cancellationToken);

    public async Task<PurchaseResult> PurchaseAsync(StoreKind store, string productId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(productId)) throw new ArgumentException("Product ID is required.", nameof(productId));
        var provider = GetProvider(store);
        if (!provider.Capabilities.CanPurchase) return new(PurchaseState.Unavailable, productId, Message: $"Purchases are unavailable for {store}.");
        var result = await provider.PurchaseAsync(productId, cancellationToken).ConfigureAwait(false);
        if (result.State == PurchaseState.Purchased && provider.Capabilities.RequiresServerReceiptVerification &&
            !await provider.VerifyReceiptAsync(result, cancellationToken).ConfigureAwait(false))
            return result with { State = PurchaseState.Failed, ErrorCode = "receipt_verification_failed", Message = "The store receipt was not verified." };
        return result;
    }

    public Task<RestoreResult> RestoreAsync(StoreKind store, CancellationToken cancellationToken = default)
    {
        var provider = GetProvider(store);
        return provider.Capabilities.CanRestore
            ? provider.RestoreAsync(cancellationToken)
            : Task.FromResult(new RestoreResult(RestoreState.Unavailable, [], $"Restore is unavailable for {store}."));
    }

    private IPurchaseProvider GetProvider(StoreKind store) => _providers.TryGetValue(store, out var provider)
        ? provider
        : throw new InvalidOperationException($"No purchase provider is registered for {store}.");
}

/// <summary>Explicit native/store SDK bridge. Implementations must forward real SDK results and receipts.</summary>
public interface IStoreBridge
{
    Task<IReadOnlyList<StoreProduct>> QueryProductsAsync(CancellationToken cancellationToken);
    Task<PurchaseResult> PurchaseAsync(string productId, CancellationToken cancellationToken);
    Task<RestoreResult> RestoreAsync(CancellationToken cancellationToken);
    Task<bool> VerifyReceiptAsync(PurchaseResult result, CancellationToken cancellationToken);
}

public sealed class SteamPurchaseProvider(IStoreBridge bridge) : BridgedPurchaseProvider(StoreKind.Steam, bridge);
public sealed class GooglePlayPurchaseProvider(IStoreBridge bridge) : BridgedPurchaseProvider(StoreKind.GooglePlay, bridge);
public sealed class AppStorePurchaseProvider(IStoreBridge bridge) : BridgedPurchaseProvider(StoreKind.AppStore, bridge);
public sealed class VirgoMarketplaceProvider(IStoreBridge bridge) : BridgedPurchaseProvider(StoreKind.VirgoMarketplace, bridge);

public abstract class BridgedPurchaseProvider(StoreKind store, IStoreBridge bridge) : IPurchaseProvider
{
    protected IStoreBridge Bridge { get; } = bridge ?? throw new ArgumentNullException(nameof(bridge));
    public StoreKind Store { get; } = store;
    public StoreCapabilities Capabilities { get; } = new(true, store is StoreKind.GooglePlay or StoreKind.AppStore, true, true);
    public Task<IReadOnlyList<StoreProduct>> GetProductsAsync(CancellationToken cancellationToken = default) => Bridge.QueryProductsAsync(cancellationToken);
    public Task<PurchaseResult> PurchaseAsync(string productId, CancellationToken cancellationToken = default) => Bridge.PurchaseAsync(productId, cancellationToken);
    public Task<RestoreResult> RestoreAsync(CancellationToken cancellationToken = default) => Bridge.RestoreAsync(cancellationToken);
    public Task<bool> VerifyReceiptAsync(PurchaseResult purchase, CancellationToken cancellationToken = default) => Bridge.VerifyReceiptAsync(purchase, cancellationToken);
}
