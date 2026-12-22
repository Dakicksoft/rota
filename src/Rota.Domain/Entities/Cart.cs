using Rota.Domain.Commerce;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Kalıcı alışveriş sepeti (Fleetbase Storefront <c>Cart</c> karşılığı). Satırlar şemasız JSON olarak
/// <see cref="Items"/>'da durur; <see cref="UniqueIdentifier"/> oturum açmamış müşterinin sepetini
/// cihaz/tarayıcı bazında bulmasını sağlar. Varsayılan ömür 7 gündür.
/// </summary>
public sealed class Cart : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    /// <summary>Sepetin varsayılan yaşam süresi — Fleetbase ile aynı.</summary>
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromDays(7);

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>İstemci tarafı sepet kimliği (cihaz/oturum) — anonim müşteri sepetini bulmak için.</summary>
    public string UniqueIdentifier { get; private set; } = null!;

    /// <summary>Sepet sahibi müşteri (Fleet-Ops <see cref="Contact"/>) — giriş yapılmışsa.</summary>
    public Guid? CustomerId { get; private set; }

    public Guid? CheckoutId { get; private set; }
    public string Currency { get; private set; } = "TRY";
    public string? DiscountCode { get; private set; }

    /// <summary>Satırlar (jsonb dizi). <see cref="GetItems"/>/<see cref="SetItems"/> ile okunup yazılır.</summary>
    public string? Items { get; private set; }

    /// <summary>Sepet olay günlüğü (jsonb) — eklendi/çıkarıldı izleri, analitik için.</summary>
    public string? Events { get; private set; }

    public DateTime ExpiresAt { get; private set; }

    private Cart() { }

    public static Cart Create(string uniqueIdentifier, DateTime now, string currency = "TRY", Guid? customerId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uniqueIdentifier);

        return new Cart
        {
            PublicId = PublicIdGenerator.New("cart"),
            UniqueIdentifier = uniqueIdentifier.Trim(),
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            CustomerId = customerId,
            Items = "[]",
            ExpiresAt = now.Add(DefaultLifetime),
        };
    }

    public IReadOnlyList<CartLineItem> GetItems() => CartItemsSerializer.Deserialize(Items);

    public void SetItems(IEnumerable<CartLineItem> items) =>
        Items = CartItemsSerializer.Serialize(items);

    /// <summary>Satır ekler; aynı ürün+varyant+eklenti bileşimi varsa adedi artırır.</summary>
    public void AddItem(CartLineItem item)
    {
        var items = GetItems().ToList();
        var match = items.FirstOrDefault(i => IsSameConfiguration(i, item));

        if (match is not null)
            items[items.IndexOf(match)] = match with { Quantity = match.Quantity + item.Quantity };
        else
            items.Add(item);

        SetItems(items);
    }

    /// <summary>Satır adedini günceller; adet 0 veya altına inerse satırı kaldırır.</summary>
    public bool UpdateItemQuantity(string lineItemId, int quantity)
    {
        var items = GetItems().ToList();
        var match = items.FirstOrDefault(i => i.Id == lineItemId);
        if (match is null) return false;

        if (quantity <= 0) items.Remove(match);
        else items[items.IndexOf(match)] = match with { Quantity = quantity };

        SetItems(items);
        return true;
    }

    public bool RemoveItem(string lineItemId)
    {
        var items = GetItems().ToList();
        var removed = items.RemoveAll(i => i.Id == lineItemId) > 0;
        if (removed) SetItems(items);
        return removed;
    }

    public void Empty() => SetItems([]);

    /// <summary>Sepet ara toplamı (kuruş) — teslimat ve bahşiş hariç.</summary>
    public long Subtotal => GetItems().Sum(i => i.Subtotal);

    public int TotalItems => GetItems().Sum(i => i.Quantity);

    public void AssignCustomer(Guid? customerId) => CustomerId = customerId;
    public void LinkCheckout(Guid? checkoutId) => CheckoutId = checkoutId;
    public void SetDiscountCode(string? code) => DiscountCode = code?.Trim();
    public void ExtendExpiry(DateTime now) => ExpiresAt = now.Add(DefaultLifetime);
    public bool IsExpired(DateTime now) => ExpiresAt <= now;
    public void SetEvents(string? eventsJson) => Events = eventsJson;

    /// <summary>
    /// İki satırın "aynı ürün" sayılıp birleştirilebilmesi için ürün, şube, varyant seçimleri ve
    /// eklentilerin tamamının eşleşmesi gerekir — farklı varyantlı aynı ürün ayrı satırdır.
    /// </summary>
    private static bool IsSameConfiguration(CartLineItem a, CartLineItem b) =>
        a.ProductId == b.ProductId
        && a.StoreLocationId == b.StoreLocationId
        && a.Variants.Select(v => v.OptionId).OrderBy(x => x).SequenceEqual(
            b.Variants.Select(v => v.OptionId).OrderBy(x => x))
        && a.Addons.Select(x => x.AddonId).OrderBy(x => x).SequenceEqual(
            b.Addons.Select(x => x.AddonId).OrderBy(x => x));
}
