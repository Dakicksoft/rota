using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Application.Pipeline;
using Rota.Domain.Commerce;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Storefront.Carts;

/// <summary>
/// Sepeti istemci kimliğiyle bulur; yoksa oluşturur (Fleetbase <c>Cart::retrieve</c>). Süresi geçmiş
/// sepet boşaltılıp süresi uzatılır — müşteri eski bir cihaz kimliğiyle dönse bile temiz sepet alır.
/// </summary>
public sealed record GetOrCreateCartCommand(string UniqueIdentifier, string Currency = "TRY", Guid? CustomerId = null)
    : IRequest<CartDto>, IRequiresValidation;

public sealed class GetOrCreateCartValidator : AbstractValidator<GetOrCreateCartCommand>
{
    public GetOrCreateCartValidator() =>
        RuleFor(x => x.UniqueIdentifier).NotEmpty().WithMessage("Sepet kimliği zorunludur.").MaximumLength(128);
}

internal sealed class GetOrCreateCartHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetOrCreateCartCommand, CartDto>
{
    public async ValueTask<CartDto> Handle(GetOrCreateCartCommand request, CancellationToken cancellationToken)
    {
        var identifier = request.UniqueIdentifier.Trim();
        var cart = await db.Carts.FirstOrDefaultAsync(c => c.UniqueIdentifier == identifier, cancellationToken);

        if (cart is null)
        {
            cart = Cart.Create(identifier, dateTime.Now, request.Currency, request.CustomerId);
            db.Carts.Add(cart);
        }
        else if (cart.IsExpired(dateTime.Now))
        {
            cart.Empty();
            cart.ExtendExpiry(dateTime.Now);
        }

        if (request.CustomerId is { } customerId) cart.AssignCustomer(customerId);

        await db.SaveChangesAsync(cancellationToken);
        return CartMapper.ToDto(cart);
    }
}

/// <summary>
/// Sepete ürün ekler. Fiyatlar <b>sunucuda</b> çözülür (ürün, varyant seçenekleri, eklentiler) —
/// istemciden gelen fiyata asla güvenilmez.
/// </summary>
public sealed record AddCartItemCommand(
    Guid CartId, Guid ProductId, int Quantity = 1,
    IReadOnlyList<Guid>? VariantOptionIds = null, IReadOnlyList<Guid>? AddonIds = null,
    Guid? StoreLocationId = null, DateTime? ScheduledAt = null)
    : IRequest<CartDto?>, IRequiresValidation;

public sealed class AddCartItemValidator : AbstractValidator<AddCartItemCommand>
{
    public AddCartItemValidator()
    {
        RuleFor(x => x.CartId).NotEmpty().WithMessage("Sepet zorunludur.");
        RuleFor(x => x.ProductId).NotEmpty().WithMessage("Ürün zorunludur.");
        RuleFor(x => x.Quantity).GreaterThan(0).WithMessage("Adet en az 1 olmalıdır.");
    }
}

internal sealed class AddCartItemHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<AddCartItemCommand, CartDto?>
{
    public async ValueTask<CartDto?> Handle(AddCartItemCommand request, CancellationToken cancellationToken)
    {
        var cart = await db.Carts.FirstOrDefaultAsync(c => c.Id == request.CartId, cancellationToken);
        if (cart is null) return null;

        var product = await db.Products.FirstOrDefaultAsync(
            p => p.Id == request.ProductId && p.IsAvailable, cancellationToken);
        if (product is null) return null;

        // Varyant seçenekleri: yalnızca BU ürünün varyantlarına ait olanlar kabul edilir; başka ürünün
        // ucuz seçeneğiyle fiyat manipülasyonu böyle engellenir.
        var variants = new List<CartVariantSelection>();
        if (request.VariantOptionIds is { Count: > 0 })
        {
            var optionIds = request.VariantOptionIds.Distinct().ToList();
            var rows = await (
                from o in db.ProductVariantOptions.AsNoTracking().Where(o => optionIds.Contains(o.Id))
                join v in db.ProductVariants.AsNoTracking().Where(v => v.ProductId == request.ProductId)
                    on o.ProductVariantId equals v.Id
                select new { v.Id, VariantName = v.Name, OptionId = o.Id, OptionName = o.Name, o.AdditionalCost })
                .ToListAsync(cancellationToken);

            variants.AddRange(rows.Select(r =>
                new CartVariantSelection(r.Id, r.OptionId, r.VariantName, r.OptionName, r.AdditionalCost)));
        }

        // Eklentiler: yalnızca ürüne bağlı eklenti kategorilerinden gelenler kabul edilir.
        var addons = new List<CartAddonSelection>();
        if (request.AddonIds is { Count: > 0 })
        {
            var addonIds = request.AddonIds.Distinct().ToList();
            var allowedCategoryIds = await db.ProductAddonCategories.AsNoTracking()
                .Where(x => x.ProductId == request.ProductId)
                .Select(x => x.CategoryId)
                .ToListAsync(cancellationToken);

            var rows = await db.ProductAddons.AsNoTracking()
                .Where(a => addonIds.Contains(a.Id) && allowedCategoryIds.Contains(a.CategoryId))
                .ToListAsync(cancellationToken);

            addons.AddRange(rows.Select(a => new CartAddonSelection(a.Id, a.Name, a.EffectivePrice)));
        }

        cart.AddItem(new CartLineItem
        {
            Id = "cart_item_" + Guid.CreateVersion7().ToString("N")[..12],
            ProductId = product.Id,
            StoreId = product.StoreId,
            StoreLocationId = request.StoreLocationId,
            Name = product.Name,
            Description = product.Description,
            Quantity = request.Quantity,
            UnitPrice = product.EffectivePrice,
            Variants = variants,
            Addons = addons,
            ScheduledAt = request.ScheduledAt,
            Weight = product.Weight,
            WeightUnit = product.WeightUnit,
        });

        cart.ExtendExpiry(dateTime.Now);
        await db.SaveChangesAsync(cancellationToken);
        return CartMapper.ToDto(cart);
    }
}

public sealed record UpdateCartItemCommand(Guid CartId, string LineItemId, int Quantity) : IRequest<CartDto?>;

internal sealed class UpdateCartItemHandler(IApplicationDbContext db) : IRequestHandler<UpdateCartItemCommand, CartDto?>
{
    public async ValueTask<CartDto?> Handle(UpdateCartItemCommand request, CancellationToken cancellationToken)
    {
        var cart = await db.Carts.FirstOrDefaultAsync(c => c.Id == request.CartId, cancellationToken);
        if (cart is null || !cart.UpdateItemQuantity(request.LineItemId, request.Quantity)) return null;

        await db.SaveChangesAsync(cancellationToken);
        return CartMapper.ToDto(cart);
    }
}

public sealed record RemoveCartItemCommand(Guid CartId, string LineItemId) : IRequest<CartDto?>;

internal sealed class RemoveCartItemHandler(IApplicationDbContext db) : IRequestHandler<RemoveCartItemCommand, CartDto?>
{
    public async ValueTask<CartDto?> Handle(RemoveCartItemCommand request, CancellationToken cancellationToken)
    {
        var cart = await db.Carts.FirstOrDefaultAsync(c => c.Id == request.CartId, cancellationToken);
        if (cart is null || !cart.RemoveItem(request.LineItemId)) return null;

        await db.SaveChangesAsync(cancellationToken);
        return CartMapper.ToDto(cart);
    }
}

public sealed record EmptyCartCommand(Guid CartId) : IRequest<CartDto?>;

internal sealed class EmptyCartHandler(IApplicationDbContext db) : IRequestHandler<EmptyCartCommand, CartDto?>
{
    public async ValueTask<CartDto?> Handle(EmptyCartCommand request, CancellationToken cancellationToken)
    {
        var cart = await db.Carts.FirstOrDefaultAsync(c => c.Id == request.CartId, cancellationToken);
        if (cart is null) return null;

        cart.Empty();
        await db.SaveChangesAsync(cancellationToken);
        return CartMapper.ToDto(cart);
    }
}

public sealed record GetCartQuery(Guid CartId) : IRequest<CartDto?>;

internal sealed class GetCartHandler(IApplicationDbContext db) : IRequestHandler<GetCartQuery, CartDto?>
{
    public async ValueTask<CartDto?> Handle(GetCartQuery request, CancellationToken cancellationToken)
    {
        var cart = await db.Carts.AsNoTracking().FirstOrDefaultAsync(c => c.Id == request.CartId, cancellationToken);
        return cart is null ? null : CartMapper.ToDto(cart);
    }
}
