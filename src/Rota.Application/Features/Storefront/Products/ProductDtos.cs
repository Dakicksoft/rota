using System.Linq.Expressions;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.Storefront.Products;

public sealed record ProductDto(
    Guid Id, string PublicId, Guid StoreId, Guid? CategoryId, string Name, string? Description,
    string Slug, string? Sku, string? Barcode, long Price, long? SalePrice, bool IsOnSale,
    long EffectivePrice, string Currency, bool IsService, bool IsAvailable, bool IsRecommended,
    bool CanPickup, ProductStatus Status, double? Weight, string? WeightUnit,
    Guid? PrimaryImageFileId, DateTime? Created);

public sealed record ProductVariantDto(
    Guid Id, string PublicId, Guid ProductId, string Name, string? Description,
    bool IsMultiselect, bool IsRequired, int? Min, int? Max,
    IReadOnlyList<ProductVariantOptionDto> Options);

public sealed record ProductVariantOptionDto(
    Guid Id, string PublicId, Guid ProductVariantId, string Name, string? Description, long AdditionalCost);

public sealed record ProductAddonDto(
    Guid Id, string PublicId, Guid CategoryId, string Name, string? Description,
    long Price, long? SalePrice, bool IsOnSale, long EffectivePrice);

/// <summary>Ürün detayı — varyant grupları (seçenekleriyle) ve sunulan eklentilerle birlikte.</summary>
public sealed record ProductDetailDto(
    ProductDto Product,
    IReadOnlyList<ProductVariantDto> Variants,
    IReadOnlyList<ProductAddonDto> Addons);

public sealed record CategoryDto(
    Guid Id, string PublicId, string Name, string? Description, string Slug,
    Guid? OwnerId, string? OwnerType, Guid? ParentId, int Order);

internal static class ProductProjections
{
    public static readonly Expression<Func<Product, ProductDto>> ToDto = p => new ProductDto(
        p.Id, p.PublicId, p.StoreId, p.CategoryId, p.Name, p.Description, p.Slug, p.Sku, p.Barcode,
        p.Price, p.SalePrice, p.IsOnSale,
        p.IsOnSale && p.SalePrice != null ? p.SalePrice.Value : p.Price,
        p.Currency, p.IsService, p.IsAvailable, p.IsRecommended, p.CanPickup, p.Status,
        p.Weight, p.WeightUnit, p.PrimaryImageFileId, p.Created);

    public static readonly Expression<Func<ProductVariantOption, ProductVariantOptionDto>> OptionToDto =
        o => new ProductVariantOptionDto(o.Id, o.PublicId, o.ProductVariantId, o.Name, o.Description, o.AdditionalCost);

    public static readonly Expression<Func<ProductAddon, ProductAddonDto>> AddonToDto = a => new ProductAddonDto(
        a.Id, a.PublicId, a.CategoryId, a.Name, a.Description, a.Price, a.SalePrice, a.IsOnSale,
        a.IsOnSale && a.SalePrice != null ? a.SalePrice.Value : a.Price);

    public static readonly Expression<Func<Category, CategoryDto>> CategoryToDto = c => new CategoryDto(
        c.Id, c.PublicId, c.Name, c.Description, c.Slug, c.OwnerId, c.OwnerType, c.ParentId, c.Order);
}
