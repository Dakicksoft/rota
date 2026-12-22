using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Domain.Enums;

namespace Rota.Application.Features.Storefront.Products;

/// <summary>
/// Ürün listesi. <paramref name="Status"/> verilmezse tüm durumlar döner (konsol görünümü);
/// müşteriye dönük vitrin <c>Published</c> + <c>IsAvailable</c> filtresiyle çağırır.
/// </summary>
public sealed record GetProductsQuery(
    int Page = 1, int PageSize = 20, Guid? StoreId = null, Guid? CategoryId = null,
    ProductStatus? Status = null, bool? AvailableOnly = null, string? Search = null)
    : IRequest<PaginatedResult<ProductDto>>;

internal sealed class GetProductsHandler(IApplicationDbContext db)
    : IRequestHandler<GetProductsQuery, PaginatedResult<ProductDto>>
{
    public async ValueTask<PaginatedResult<ProductDto>> Handle(GetProductsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Products.AsNoTracking();
        if (request.StoreId is { } storeId) query = query.Where(p => p.StoreId == storeId);
        if (request.CategoryId is { } categoryId) query = query.Where(p => p.CategoryId == categoryId);
        if (request.Status is { } status) query = query.Where(p => p.Status == status);
        if (request.AvailableOnly is true) query = query.Where(p => p.IsAvailable);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim().ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(s)
                || (p.Sku != null && p.Sku.ToLower().Contains(s))
                || (p.Barcode != null && p.Barcode.Contains(s)));
        }

        var ordered = query.OrderByDescending(p => p.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered
            .Skip((page - 1) * size).Take(size)
            .Select(ProductProjections.ToDto)
            .ToListAsync(cancellationToken);

        return new PaginatedResult<ProductDto>(items, total, page, size);
    }
}

/// <summary>Ürün detayı: varyant grupları + seçenekleri + bağlı eklentiler.</summary>
public sealed record GetProductQuery(Guid Id) : IRequest<ProductDetailDto?>;

internal sealed class GetProductHandler(IApplicationDbContext db) : IRequestHandler<GetProductQuery, ProductDetailDto?>
{
    public async ValueTask<ProductDetailDto?> Handle(GetProductQuery request, CancellationToken cancellationToken)
    {
        var product = await db.Products.AsNoTracking()
            .Where(p => p.Id == request.Id)
            .Select(ProductProjections.ToDto)
            .FirstOrDefaultAsync(cancellationToken);

        if (product is null) return null;

        var variants = await db.ProductVariants.AsNoTracking()
            .Where(v => v.ProductId == request.Id)
            .OrderBy(v => v.Created)
            .ToListAsync(cancellationToken);

        var variantIds = variants.Select(v => v.Id).ToList();
        var options = await db.ProductVariantOptions.AsNoTracking()
            .Where(o => variantIds.Contains(o.ProductVariantId))
            .OrderBy(o => o.Created)
            .Select(ProductProjections.OptionToDto)
            .ToListAsync(cancellationToken);

        var variantDtos = variants.Select(v => new ProductVariantDto(
                v.Id, v.PublicId, v.ProductId, v.Name, v.Description,
                v.IsMultiselect, v.IsRequired, v.Min, v.Max,
                options.Where(o => o.ProductVariantId == v.Id).ToList()))
            .ToList();

        // Eklentiler ürüne doğrudan değil, bağlı eklenti kategorileri üzerinden sunulur.
        var addonCategoryIds = await db.ProductAddonCategories.AsNoTracking()
            .Where(x => x.ProductId == request.Id)
            .Select(x => x.CategoryId)
            .ToListAsync(cancellationToken);

        var addons = addonCategoryIds.Count == 0
            ? []
            : await db.ProductAddons.AsNoTracking()
                .Where(a => addonCategoryIds.Contains(a.CategoryId))
                .OrderBy(a => a.Name)
                .Select(ProductProjections.AddonToDto)
                .ToListAsync(cancellationToken);

        return new ProductDetailDto(product, variantDtos, addons);
    }
}

/// <summary>Kategoriler — sahip tipine göre (ör. <c>store</c> ürün kategorileri, <c>addon</c> eklenti grupları).</summary>
public sealed record GetCategoriesQuery(string? OwnerType = null, Guid? OwnerId = null, Guid? ParentId = null)
    : IRequest<IReadOnlyList<CategoryDto>>;

internal sealed class GetCategoriesHandler(IApplicationDbContext db)
    : IRequestHandler<GetCategoriesQuery, IReadOnlyList<CategoryDto>>
{
    public async ValueTask<IReadOnlyList<CategoryDto>> Handle(GetCategoriesQuery request, CancellationToken cancellationToken)
    {
        var query = db.Categories.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.OwnerType))
        {
            var ownerType = request.OwnerType.Trim().ToLower();
            query = query.Where(c => c.OwnerType == ownerType);
        }
        if (request.OwnerId is { } ownerId) query = query.Where(c => c.OwnerId == ownerId);
        if (request.ParentId is { } parentId) query = query.Where(c => c.ParentId == parentId);

        return await query
            .OrderBy(c => c.Order).ThenBy(c => c.Name)
            .Select(ProductProjections.CategoryToDto)
            .ToListAsync(cancellationToken);
    }
}

/// <summary>Bir eklenti kategorisindeki eklentiler (konsolda kategori düzenlerken kullanılır).</summary>
public sealed record GetProductAddonsQuery(Guid CategoryId) : IRequest<IReadOnlyList<ProductAddonDto>>;

internal sealed class GetProductAddonsHandler(IApplicationDbContext db)
    : IRequestHandler<GetProductAddonsQuery, IReadOnlyList<ProductAddonDto>>
{
    public async ValueTask<IReadOnlyList<ProductAddonDto>> Handle(GetProductAddonsQuery request, CancellationToken cancellationToken) =>
        await db.ProductAddons.AsNoTracking()
            .Where(a => a.CategoryId == request.CategoryId)
            .OrderBy(a => a.Name)
            .Select(ProductProjections.AddonToDto)
            .ToListAsync(cancellationToken);
}
