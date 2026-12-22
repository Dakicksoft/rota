using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Storefront.Discounts;

public sealed record DiscountDto(
    Guid Id, string PublicId, string Code, string Name, string? Description,
    DiscountType Type, long Value, long? MaxDiscountAmount, long MinimumSubtotal,
    DateTime? StartsAt, DateTime? EndsAt, int? UsageLimit, int? PerCustomerLimit,
    int UsedCount, Guid? StoreId, bool IsActive, DateTime? Created);

/// <summary>
/// Kupon denetiminin sonucu. Reddedildiğinde sebebi de döner — müşteriye "kupon geçersiz"
/// demek yerine neden geçersiz olduğunu söylemek gerekir.
/// </summary>
public sealed record DiscountCheckDto(
    bool IsValid, string Message, string? Code, DiscountType? Type,
    long DiscountAmount, long Subtotal, long DeliveryFee, long Total);

// ── Yönetim ──────────────────────────────────────────────────────────────────
public sealed record GetDiscountsQuery(bool ActiveOnly = false) : IRequest<IReadOnlyList<DiscountDto>>;

internal sealed class GetDiscountsHandler(IApplicationDbContext db)
    : IRequestHandler<GetDiscountsQuery, IReadOnlyList<DiscountDto>>
{
    public async ValueTask<IReadOnlyList<DiscountDto>> Handle(
        GetDiscountsQuery request, CancellationToken cancellationToken)
    {
        var query = db.Discounts.AsNoTracking();
        if (request.ActiveOnly) query = query.Where(d => d.IsActive);

        return await query
            .OrderByDescending(d => d.Created)
            .Select(d => new DiscountDto(
                d.Id, d.PublicId, d.Code, d.Name, d.Description, d.Type, d.Value,
                d.MaxDiscountAmount, d.MinimumSubtotal, d.StartsAt, d.EndsAt,
                d.UsageLimit, d.PerCustomerLimit, d.UsedCount, d.StoreId, d.IsActive, d.Created))
            .ToListAsync(cancellationToken);
    }
}

public sealed record CreateDiscountCommand(
    string Code, string Name, DiscountType Type, long Value, long MinimumSubtotal,
    long? MaxDiscountAmount, DateTime? StartsAt, DateTime? EndsAt,
    int? UsageLimit, int? PerCustomerLimit, Guid? StoreId, string? Description)
    : IRequest<Guid?>;

internal sealed class CreateDiscountHandler(IApplicationDbContext db)
    : IRequestHandler<CreateDiscountCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(CreateDiscountCommand request, CancellationToken cancellationToken)
    {
        var code = Discount.NormalizeCode(request.Code);

        // Aynı kod iki kampanyada olursa hangisinin uygulanacağı belirsizleşir.
        if (await db.Discounts.AnyAsync(d => d.Code == code, cancellationToken))
            return null;

        var discount = Discount.Create(
            request.Code, request.Name, request.Type, request.Value, request.MinimumSubtotal,
            request.MaxDiscountAmount, request.StartsAt, request.EndsAt,
            request.UsageLimit, request.PerCustomerLimit, request.StoreId, request.Description);

        db.Discounts.Add(discount);
        await db.SaveChangesAsync(cancellationToken);
        return discount.Id;
    }
}

public sealed record UpdateDiscountCommand(
    Guid Id, string Name, string? Description, long Value, long MinimumSubtotal,
    long? MaxDiscountAmount, DateTime? StartsAt, DateTime? EndsAt,
    int? UsageLimit, int? PerCustomerLimit, bool IsActive) : IRequest<bool>;

internal sealed class UpdateDiscountHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateDiscountCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateDiscountCommand request, CancellationToken cancellationToken)
    {
        var discount = await db.Discounts.FirstOrDefaultAsync(d => d.Id == request.Id, cancellationToken);
        if (discount is null) return false;

        discount.Update(
            request.Name, request.Description, request.Value, request.MinimumSubtotal,
            request.MaxDiscountAmount, request.StartsAt, request.EndsAt,
            request.UsageLimit, request.PerCustomerLimit);

        discount.SetActive(request.IsActive);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteDiscountCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteDiscountHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<DeleteDiscountCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteDiscountCommand request, CancellationToken cancellationToken)
    {
        var discount = await db.Discounts.FirstOrDefaultAsync(d => d.Id == request.Id, cancellationToken);
        if (discount is null) return false;

        discount.Deleted = dateTime.Now;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

/// <summary>Kampanya etkisi: kaç kez kullanıldı, ne kadar indirim verildi, ne kadar ciro getirdi.</summary>
public sealed record DiscountUsageDto(
    Guid DiscountId, string Code, string Name, int RedemptionCount,
    long TotalDiscount, long TotalSubtotal);

public sealed record GetDiscountUsageQuery : IRequest<IReadOnlyList<DiscountUsageDto>>;

internal sealed class GetDiscountUsageHandler(IApplicationDbContext db)
    : IRequestHandler<GetDiscountUsageQuery, IReadOnlyList<DiscountUsageDto>>
{
    public async ValueTask<IReadOnlyList<DiscountUsageDto>> Handle(
        GetDiscountUsageQuery request, CancellationToken cancellationToken)
    {
        var discounts = await db.Discounts.AsNoTracking()
            .Select(d => new { d.Id, d.Code, d.Name })
            .ToListAsync(cancellationToken);

        var redemptions = await db.DiscountRedemptions.AsNoTracking()
            .GroupBy(r => r.DiscountId)
            .Select(g => new
            {
                DiscountId = g.Key,
                Count = g.Count(),
                Discount = g.Sum(r => r.DiscountAmount),
                Subtotal = g.Sum(r => r.Subtotal),
            })
            .ToDictionaryAsync(x => x.DiscountId, cancellationToken);

        return discounts
            .Select(d =>
            {
                var usage = redemptions.GetValueOrDefault(d.Id);
                return new DiscountUsageDto(
                    d.Id, d.Code, d.Name, usage?.Count ?? 0,
                    usage?.Discount ?? 0, usage?.Subtotal ?? 0);
            })
            .OrderByDescending(d => d.RedemptionCount)
            .ToList();
    }
}

// ── Sepette kupon ────────────────────────────────────────────────────────────
/// <summary>
/// Kuponu sepete uygular. Kod geçerliyse sepete yazılır; geçersizse sepet değişmez ve
/// sebep döner.
/// </summary>
public sealed record ApplyDiscountToCartCommand(Guid CartId, string Code, long DeliveryFee = 0)
    : IRequest<DiscountCheckDto?>;

internal sealed class ApplyDiscountToCartHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<ApplyDiscountToCartCommand, DiscountCheckDto?>
{
    public async ValueTask<DiscountCheckDto?> Handle(
        ApplyDiscountToCartCommand request, CancellationToken cancellationToken)
    {
        var cart = await db.Carts.FirstOrDefaultAsync(c => c.Id == request.CartId, cancellationToken);
        if (cart is null) return null;

        var subtotal = cart.Subtotal;
        var storeId = cart.GetItems().FirstOrDefault()?.StoreId;

        var check = await DiscountEvaluator.EvaluateAsync(
            db, request.Code, subtotal, request.DeliveryFee, dateTime.Now,
            storeId, cart.CustomerId, cancellationToken);

        // Geçersiz kupon sepete yazılmaz: bir sonraki ekranda "indirim uygulandı"
        // sanılmasın.
        if (check.IsValid)
        {
            cart.SetDiscountCode(Discount.NormalizeCode(request.Code));
            await db.SaveChangesAsync(cancellationToken);
        }

        return check;
    }
}

public sealed record RemoveDiscountFromCartCommand(Guid CartId) : IRequest<bool>;

internal sealed class RemoveDiscountFromCartHandler(IApplicationDbContext db)
    : IRequestHandler<RemoveDiscountFromCartCommand, bool>
{
    public async ValueTask<bool> Handle(
        RemoveDiscountFromCartCommand request, CancellationToken cancellationToken)
    {
        var cart = await db.Carts.FirstOrDefaultAsync(c => c.Id == request.CartId, cancellationToken);
        if (cart is null) return false;

        cart.SetDiscountCode(null);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

/// <summary>
/// Kupon denetimi ve kullanım kaydı. Sepet, teklif ve sipariş akışı aynı kuralı görsün
/// diye tek yerde toplandı.
/// </summary>
public static class DiscountEvaluator
{
    public static async Task<DiscountCheckDto> EvaluateAsync(
        IApplicationDbContext db, string? code, long subtotal, long deliveryFee,
        DateTime now, Guid? storeId, Guid? customerId, CancellationToken ct)
    {
        var normalized = Discount.NormalizeCode(code);

        if (normalized.Length == 0)
            return Invalid(DiscountRejection.NotFound, subtotal, deliveryFee);

        var discount = await db.Discounts.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Code == normalized, ct);

        if (discount is null)
            return Invalid(DiscountRejection.NotFound, subtotal, deliveryFee);

        // Müşteri başına limit ancak müşteri belliyken uygulanabilir; misafir sepette
        // yalnızca toplam limit işler.
        var customerUseCount = customerId is { } id
            ? await db.DiscountRedemptions.AsNoTracking()
                .CountAsync(r => r.DiscountId == discount.Id && r.CustomerId == id, ct)
            : 0;

        var rejection = discount.Validate(subtotal, now, storeId, customerUseCount);
        if (rejection != DiscountRejection.None)
            return Invalid(rejection, subtotal, deliveryFee, discount.Code);

        var amount = discount.ComputeDiscount(subtotal, deliveryFee);

        return new DiscountCheckDto(
            true, Discount.Label(DiscountRejection.None), discount.Code, discount.Type,
            amount, subtotal, deliveryFee, Math.Max(0, subtotal + deliveryFee - amount));
    }

    /// <summary>
    /// Kuponu kullanılmış sayar. Sipariş kesinleştiğinde çağrılır — sepete eklemek
    /// kullanım değildir, müşteri vazgeçebilir.
    /// </summary>
    public static async Task<bool> RedeemAsync(
        IApplicationDbContext db, string? code, long discountAmount, long subtotal,
        DateTime now, Guid? customerId, Guid? orderId, Guid? cartId, CancellationToken ct)
    {
        var normalized = Discount.NormalizeCode(code);
        if (normalized.Length == 0) return false;

        var discount = await db.Discounts.FirstOrDefaultAsync(d => d.Code == normalized, ct);
        if (discount is null) return false;

        discount.RecordUse();

        var redemption = DiscountRedemption.Create(
            discount.Id, discountAmount, subtotal, now, customerId, orderId, cartId);

        redemption.CompanyId = discount.CompanyId;
        db.DiscountRedemptions.Add(redemption);

        await db.SaveChangesAsync(ct);
        return true;
    }

    private static DiscountCheckDto Invalid(
        DiscountRejection rejection, long subtotal, long deliveryFee, string? code = null) =>
        new(false, Discount.Label(rejection), code, null, 0, subtotal, deliveryFee,
            subtotal + deliveryFee);
}
