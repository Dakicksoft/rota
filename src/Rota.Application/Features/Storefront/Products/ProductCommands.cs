using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.Storefront.Products;

public sealed record VariantOptionInput(string Name, long AdditionalCost = 0, string? Description = null);

public sealed record VariantInput(
    string Name, string? Description = null, bool IsMultiselect = false, bool IsRequired = false,
    int? Min = null, int? Max = null, IReadOnlyList<VariantOptionInput>? Options = null);

/// <summary>
/// Ürünü varyant grupları ve seçenekleriyle birlikte tek işlemde oluşturur. Id'ler istemci-üretimli
/// uuidv7 olduğundan alt kayıtlar kayıt öncesi bağlanabilir (<c>CreateOrder</c> ile aynı desen).
/// </summary>
public sealed record CreateProductCommand(
    Guid StoreId, string Name, long Price, string? Description = null, Guid? CategoryId = null,
    string? Sku = null, string? Barcode = null, string Currency = "TRY", bool IsService = false,
    double? Weight = null, string? WeightUnit = null, ProductStatus Status = ProductStatus.Draft,
    long? SalePrice = null, IReadOnlyList<VariantInput>? Variants = null)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateProductValidator : AbstractValidator<CreateProductCommand>
{
    public CreateProductValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty().WithMessage("Mağaza zorunludur.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Ürün adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Price).GreaterThanOrEqualTo(0).WithMessage("Fiyat negatif olamaz.");
        RuleFor(x => x.SalePrice).GreaterThanOrEqualTo(0).When(x => x.SalePrice.HasValue)
            .WithMessage("İndirimli fiyat negatif olamaz.");
        RuleForEach(x => x.Variants).ChildRules(v =>
        {
            v.RuleFor(i => i.Name).NotEmpty().WithMessage("Varyant adı zorunludur.").MaximumLength(256);
            v.RuleForEach(i => i.Options).ChildRules(o =>
                o.RuleFor(i => i.Name).NotEmpty().WithMessage("Seçenek adı zorunludur.").MaximumLength(256));
        });
    }
}

internal sealed class CreateProductHandler(IApplicationDbContext db) : IRequestHandler<CreateProductCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateProductCommand request, CancellationToken cancellationToken)
    {
        var product = Product.Create(
            request.StoreId, request.Name, request.Price, request.Description, request.CategoryId,
            request.Sku, request.Barcode, request.Currency, request.IsService,
            request.Weight, request.WeightUnit, request.Status);

        if (request.SalePrice is { } sale) product.SetSale(sale);
        db.Products.Add(product);

        foreach (var v in request.Variants ?? [])
        {
            var variant = ProductVariant.Create(
                product.Id, v.Name, v.Description, v.IsMultiselect, v.IsRequired, v.Min, v.Max);
            db.ProductVariants.Add(variant);

            foreach (var o in v.Options ?? [])
                db.ProductVariantOptions.Add(
                    ProductVariantOption.Create(variant.Id, o.Name, o.AdditionalCost, o.Description));
        }

        await db.SaveChangesAsync(cancellationToken);
        return product.Id;
    }
}

public sealed record UpdateProductCommand(
    Guid Id, string Name, long Price, string? Description, Guid? CategoryId,
    string? Sku, string? Barcode, long? SalePrice, bool IsAvailable, bool IsRecommended,
    bool CanPickup, ProductStatus Status)
    : IRequest<bool>, IRequiresValidation;

public sealed class UpdateProductValidator : AbstractValidator<UpdateProductCommand>
{
    public UpdateProductValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Ürün adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Price).GreaterThanOrEqualTo(0).WithMessage("Fiyat negatif olamaz.");
    }
}

internal sealed class UpdateProductHandler(IApplicationDbContext db) : IRequestHandler<UpdateProductCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateProductCommand request, CancellationToken cancellationToken)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == request.Id, cancellationToken);
        if (product is null) return false;

        product.Update(request.Name, request.Description, request.Price, request.CategoryId,
            request.Sku, request.Barcode);
        product.SetSale(request.SalePrice);
        product.SetAvailability(request.IsAvailable);
        product.SetFlags(request.IsRecommended, request.CanPickup);
        product.SetStatus(request.Status);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteProductCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteProductHandler(IApplicationDbContext db) : IRequestHandler<DeleteProductCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteProductCommand request, CancellationToken cancellationToken)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == request.Id, cancellationToken);
        if (product is null) return false;

        db.Products.Remove(product);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Kategoriler ve eklentiler ───────────────────────────────────────────────────

public sealed record CreateCategoryCommand(
    string Name, string? Description = null, Guid? OwnerId = null, string? OwnerType = "store",
    Guid? ParentId = null, int Order = 0)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateCategoryValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryValidator() =>
        RuleFor(x => x.Name).NotEmpty().WithMessage("Kategori adı zorunludur.").MaximumLength(256);
}

internal sealed class CreateCategoryHandler(IApplicationDbContext db) : IRequestHandler<CreateCategoryCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateCategoryCommand request, CancellationToken cancellationToken)
    {
        var category = Category.Create(
            request.Name, request.Description, request.OwnerId, request.OwnerType,
            request.ParentId, request.Order);

        db.Categories.Add(category);
        await db.SaveChangesAsync(cancellationToken);
        return category.Id;
    }
}

public sealed record DeleteCategoryCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteCategoryHandler(IApplicationDbContext db) : IRequestHandler<DeleteCategoryCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteCategoryCommand request, CancellationToken cancellationToken)
    {
        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (category is null) return false;

        db.Categories.Remove(category);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record CreateProductAddonCommand(Guid CategoryId, string Name, long Price, string? Description = null)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateProductAddonValidator : AbstractValidator<CreateProductAddonCommand>
{
    public CreateProductAddonValidator()
    {
        RuleFor(x => x.CategoryId).NotEmpty().WithMessage("Eklenti kategorisi zorunludur.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Eklenti adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Price).GreaterThanOrEqualTo(0).WithMessage("Fiyat negatif olamaz.");
    }
}

internal sealed class CreateProductAddonHandler(IApplicationDbContext db)
    : IRequestHandler<CreateProductAddonCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateProductAddonCommand request, CancellationToken cancellationToken)
    {
        var addon = ProductAddon.Create(request.CategoryId, request.Name, request.Price, request.Description);
        db.ProductAddons.Add(addon);
        await db.SaveChangesAsync(cancellationToken);
        return addon.Id;
    }
}

/// <summary>Bir ürüne eklenti kategorisi bağlar (hangi eklentilerin sunulacağını belirler).</summary>
public sealed record AttachAddonCategoryCommand(
    Guid ProductId, Guid CategoryId, int? MaxSelectable = null, bool IsRequired = false,
    string? ExcludedAddonsJson = null)
    : IRequest<Guid>;

internal sealed class AttachAddonCategoryHandler(IApplicationDbContext db)
    : IRequestHandler<AttachAddonCategoryCommand, Guid>
{
    public async ValueTask<Guid> Handle(AttachAddonCategoryCommand request, CancellationToken cancellationToken)
    {
        var existing = await db.ProductAddonCategories.FirstOrDefaultAsync(
            x => x.ProductId == request.ProductId && x.CategoryId == request.CategoryId, cancellationToken);
        if (existing is not null) return existing.Id;

        var link = ProductAddonCategory.Create(
            request.ProductId, request.CategoryId, request.MaxSelectable, request.IsRequired,
            request.ExcludedAddonsJson);

        db.ProductAddonCategories.Add(link);
        await db.SaveChangesAsync(cancellationToken);
        return link.Id;
    }
}
