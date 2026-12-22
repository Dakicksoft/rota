using Rota.Domain.Common;
using Rota.Domain.Enums;

namespace Rota.Domain.Entities;

/// <summary>
/// Satılabilir ürün/hizmet (Fleetbase Storefront <c>Product</c> karşılığı). Fiyatlar <b>kuruş</b> (long).
/// Checkout sırasında her sepet satırı bir Fleet-Ops <see cref="Parcel"/>'ına dönüşür — fiziksel
/// teslimat zinciri buradan başlar.
/// </summary>
public sealed class Product : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid StoreId { get; private set; }
    public Guid? CategoryId { get; private set; }

    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }
    public string Slug { get; private set; } = null!;
    public string? Sku { get; private set; }
    public string? Barcode { get; private set; }

    /// <summary>Liste fiyatı (kuruş).</summary>
    public long Price { get; private set; }

    /// <summary>İndirimli fiyat (kuruş) — <see cref="IsOnSale"/> true iken geçerli fiyat budur.</summary>
    public long? SalePrice { get; private set; }

    public bool IsOnSale { get; private set; }
    public string Currency { get; private set; } = "TRY";

    /// <summary>Fiziksel ürün değil (kurulum, montaj vb.) — teslimat gerektirmeyebilir.</summary>
    public bool IsService { get; private set; }

    public bool IsAvailable { get; private set; } = true;
    public bool IsRecommended { get; private set; }

    /// <summary>Müşteri şubeden teslim alabilir (pickup siparişi).</summary>
    public bool CanPickup { get; private set; } = true;

    public ProductStatus Status { get; private set; } = ProductStatus.Draft;

    /// <summary>Kargo/teslimat hesapları için ağırlık.</summary>
    public double? Weight { get; private set; }
    public string? WeightUnit { get; private set; }

    public Guid? PrimaryImageFileId { get; private set; }
    public string? Tags { get; private set; }
    public string? Meta { get; private set; }

    private Product() { }

    public static Product Create(
        Guid storeId, string name, long price, string? description = null, Guid? categoryId = null,
        string? sku = null, string? barcode = null, string currency = "TRY", bool isService = false,
        double? weight = null, string? weightUnit = null, ProductStatus status = ProductStatus.Draft)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(price);

        return new Product
        {
            PublicId = PublicIdGenerator.New("product"),
            StoreId = storeId,
            CategoryId = categoryId,
            Name = name.Trim(),
            Description = description?.Trim(),
            Slug = Category.Slugify(name),
            Sku = sku?.Trim(),
            Barcode = barcode?.Trim(),
            Price = price,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            IsService = isService,
            Weight = weight,
            WeightUnit = weightUnit?.Trim(),
            Status = status,
        };
    }

    public void Update(string name, string? description, long price, Guid? categoryId, string? sku, string? barcode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(price);

        Name = name.Trim();
        Description = description?.Trim();
        Slug = Category.Slugify(name);
        Price = price;
        CategoryId = categoryId;
        Sku = sku?.Trim();
        Barcode = barcode?.Trim();
    }

    /// <summary>İndirim uygular; <paramref name="salePrice"/> null ise indirimi kaldırır.</summary>
    public void SetSale(long? salePrice)
    {
        if (salePrice is null) { SalePrice = null; IsOnSale = false; return; }
        ArgumentOutOfRangeException.ThrowIfNegative(salePrice.Value);
        SalePrice = salePrice;
        IsOnSale = true;
    }

    /// <summary>Sepet hesabında kullanılacak geçerli birim fiyat (kuruş).</summary>
    public long EffectivePrice => IsOnSale && SalePrice is { } sale ? sale : Price;

    public void SetStatus(ProductStatus status) => Status = status;
    public void SetAvailability(bool isAvailable) => IsAvailable = isAvailable;
    public void SetFlags(bool isRecommended, bool canPickup)
    {
        IsRecommended = isRecommended;
        CanPickup = canPickup;
    }
    public void SetPrimaryImage(Guid? fileId) => PrimaryImageFileId = fileId;
}

/// <summary>
/// Ürün varyant grubu (Fleetbase <c>ProductVariant</c>) — ör. "Boyut", "Renk". Seçenekler
/// <see cref="ProductVariantOption"/> satırlarıdır; <see cref="IsMultiselect"/> ve <see cref="Min"/>/
/// <see cref="Max"/> seçim kurallarını belirler.
/// </summary>
public sealed class ProductVariant : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid ProductId { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }

    public bool IsMultiselect { get; private set; }
    public bool IsRequired { get; private set; }
    public int? Min { get; private set; }
    public int? Max { get; private set; }

    private ProductVariant() { }

    public static ProductVariant Create(
        Guid productId, string name, string? description = null,
        bool isMultiselect = false, bool isRequired = false, int? min = null, int? max = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new ProductVariant
        {
            PublicId = PublicIdGenerator.New("variant"),
            ProductId = productId,
            Name = name.Trim(),
            Description = description?.Trim(),
            IsMultiselect = isMultiselect,
            IsRequired = isRequired,
            Min = min,
            Max = max,
        };
    }
}

/// <summary>
/// Varyant seçeneği — ör. "Büyük (+15 TL)". <see cref="AdditionalCost"/> sepet satır fiyatına eklenir (kuruş).
/// </summary>
public sealed class ProductVariantOption : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid ProductVariantId { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }

    /// <summary>Ek maliyet (kuruş) — negatif olabilir (indirimli seçenek).</summary>
    public long AdditionalCost { get; private set; }

    private ProductVariantOption() { }

    public static ProductVariantOption Create(
        Guid productVariantId, string name, long additionalCost = 0, string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new ProductVariantOption
        {
            PublicId = PublicIdGenerator.New("variant_option"),
            ProductVariantId = productVariantId,
            Name = name.Trim(),
            Description = description?.Trim(),
            AdditionalCost = additionalCost,
        };
    }
}

/// <summary>
/// Ürüne eklenebilen ilave (Fleetbase <c>ProductAddon</c>) — ör. "Ekstra peynir". Bir eklenti
/// kategorisine (<see cref="Category"/>, OwnerType=<c>addon</c>) bağlıdır ve
/// <see cref="ProductAddonCategory"/> üzerinden ürünlere sunulur.
/// </summary>
public sealed class ProductAddon : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid CategoryId { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }

    public long Price { get; private set; }
    public long? SalePrice { get; private set; }
    public bool IsOnSale { get; private set; }

    private ProductAddon() { }

    public static ProductAddon Create(Guid categoryId, string name, long price, string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(price);

        return new ProductAddon
        {
            PublicId = PublicIdGenerator.New("addon"),
            CategoryId = categoryId,
            Name = name.Trim(),
            Description = description?.Trim(),
            Price = price,
        };
    }

    public void SetSale(long? salePrice)
    {
        if (salePrice is null) { SalePrice = null; IsOnSale = false; return; }
        ArgumentOutOfRangeException.ThrowIfNegative(salePrice.Value);
        SalePrice = salePrice;
        IsOnSale = true;
    }

    /// <summary>Sepet hesabında kullanılacak geçerli fiyat (kuruş).</summary>
    public long EffectivePrice => IsOnSale && SalePrice is { } sale ? sale : Price;
}

/// <summary>
/// Ürün ↔ eklenti kategorisi bağı: bir ürüne hangi eklenti grubunun, hangi kurallarla sunulacağını
/// belirler. <see cref="ExcludedAddons"/> (JSON id dizisi) o üründe gizlenecek eklentileri tutar.
/// </summary>
public sealed class ProductAddonCategory : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid ProductId { get; private set; }
    public Guid CategoryId { get; private set; }

    public string? ExcludedAddons { get; private set; }
    public int? MaxSelectable { get; private set; }
    public bool IsRequired { get; private set; }

    private ProductAddonCategory() { }

    public static ProductAddonCategory Create(
        Guid productId, Guid categoryId, int? maxSelectable = null, bool isRequired = false,
        string? excludedAddonsJson = null) =>
        new()
        {
            ProductId = productId,
            CategoryId = categoryId,
            MaxSelectable = maxSelectable,
            IsRequired = isRequired,
            ExcludedAddons = excludedAddonsJson,
        };
}
