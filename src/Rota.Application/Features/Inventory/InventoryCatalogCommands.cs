using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;

namespace Rota.Application.Features.Inventory;

/// <summary>
/// Depo ve stok kartı tanımlarının düzenlenmesi, pasife alınması ve silinmesi.
///
/// <para><b>Silme burada yumuşak:</b> iki varlık da <c>BaseAuditableSoftDeleteEntity</c>,
/// yani <c>Remove</c> çağrısı interceptor tarafından <c>Deleted = now</c>'a çevriliyor ve
/// kayıt global süzgeçle gizleniyor. Sürücü/araçtaki gibi yetim referans riski bu yüzden
/// yok — hareket satırları hâlâ gerçek bir satıra bakıyor.</para>
///
/// <para><b>Yine de engeller var</b>, ama sebebi bütünlük değil operasyon: içinde mal duran
/// depo gizlenirse o mal raporlardan düşer ve kimse nerede olduğunu bilemez. Önce sayım ya
/// da transferle boşaltılması gerekir.</para>
/// </summary>
public sealed record CatalogResult(bool Found, bool Done, string? Error = null)
{
    public static readonly CatalogResult NotFound = new(false, false);
    public static CatalogResult Blocked(string error) => new(true, false, error);
    public static readonly CatalogResult Ok = new(true, true);
}

// ── Depo ─────────────────────────────────────────────────────────────────────

/// <summary>Depo kodu değiştirilemiyor: hareket geçmişi ve etiketler koda göre okunuyor.</summary>
public sealed record UpdateWarehouseCommand(Guid Id, string Name, Guid? PlaceId, string? Notes)
    : IRequest<bool>, IRequiresValidation;

public sealed class UpdateWarehouseValidator : AbstractValidator<UpdateWarehouseCommand>
{
    public UpdateWarehouseValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().WithMessage("Depo adı zorunludur.").MaximumLength(256);
    }
}

internal sealed class UpdateWarehouseHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateWarehouseCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateWarehouseCommand request, CancellationToken cancellationToken)
    {
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == request.Id, cancellationToken);
        if (warehouse is null) return false;

        warehouse.Update(request.Name, request.PlaceId, request.Notes);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record SetWarehouseActiveCommand(Guid Id, bool Active) : IRequest<bool>;

internal sealed class SetWarehouseActiveHandler(IApplicationDbContext db)
    : IRequestHandler<SetWarehouseActiveCommand, bool>
{
    public async ValueTask<bool> Handle(SetWarehouseActiveCommand request, CancellationToken cancellationToken)
    {
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == request.Id, cancellationToken);
        if (warehouse is null) return false;

        warehouse.SetActive(request.Active);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteWarehouseCommand(Guid Id) : IRequest<CatalogResult>;

internal sealed class DeleteWarehouseHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteWarehouseCommand, CatalogResult>
{
    public async ValueTask<CatalogResult> Handle(DeleteWarehouseCommand request, CancellationToken cancellationToken)
    {
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == request.Id, cancellationToken);
        if (warehouse is null)
            return CatalogResult.NotFound;

        var id = request.Id;

        // Bakiyesi sıfır olmayan kalemler: depo gizlenirse bu mal raporlardan düşer.
        var doluKalem = await db.StockBalances
            .CountAsync(b => b.WarehouseId == id && b.Quantity != 0, cancellationToken);

        if (doluKalem > 0)
            return CatalogResult.Blocked(
                $"Bu depoda {doluKalem} kalem mal duruyor, silinemez. Önce transfer edin ya da çıkış yapın.");

        var altDepo = await db.Warehouses.CountAsync(w => w.ParentId == id, cancellationToken);
        if (altDepo > 0)
            return CatalogResult.Blocked(
                $"Bu deponun {altDepo} alt bölmesi var, silinemez. Önce onları silin.");

        db.Warehouses.Remove(warehouse);
        await db.SaveChangesAsync(cancellationToken);
        return CatalogResult.Ok;
    }
}

// ── Stok kartı ───────────────────────────────────────────────────────────────

/// <summary>Kart kodu ve kategorisi değiştirilemiyor: ikisi de muhasebe hesabını belirliyor.</summary>
public sealed record UpdateStockItemCommand(
    Guid Id, string Name, string Unit, long? ReorderLevel, Guid? PreferredVendorId)
    : IRequest<bool>, IRequiresValidation;

public sealed class UpdateStockItemValidator : AbstractValidator<UpdateStockItemCommand>
{
    public UpdateStockItemValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().WithMessage("Stok adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Unit).NotEmpty().WithMessage("Birim zorunludur.").MaximumLength(16);
        RuleFor(x => x.ReorderLevel).GreaterThanOrEqualTo(0)
            .When(x => x.ReorderLevel.HasValue)
            .WithMessage("Kritik seviye negatif olamaz.");
    }
}

internal sealed class UpdateStockItemHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateStockItemCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateStockItemCommand request, CancellationToken cancellationToken)
    {
        var item = await db.StockItems.FirstOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (item is null) return false;

        item.Update(request.Name, request.Unit, request.ReorderLevel, request.PreferredVendorId);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record SetStockItemActiveCommand(Guid Id, bool Active) : IRequest<bool>;

internal sealed class SetStockItemActiveHandler(IApplicationDbContext db)
    : IRequestHandler<SetStockItemActiveCommand, bool>
{
    public async ValueTask<bool> Handle(SetStockItemActiveCommand request, CancellationToken cancellationToken)
    {
        var item = await db.StockItems.FirstOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (item is null) return false;

        item.SetActive(request.Active);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteStockItemCommand(Guid Id) : IRequest<CatalogResult>;

internal sealed class DeleteStockItemHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteStockItemCommand, CatalogResult>
{
    public async ValueTask<CatalogResult> Handle(DeleteStockItemCommand request, CancellationToken cancellationToken)
    {
        var item = await db.StockItems.FirstOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (item is null)
            return CatalogResult.NotFound;

        var id = request.Id;

        // Elde mal varken kartı gizlemek, envanter değerini bilançodan sessizce düşürür.
        var kalanBakiye = await db.StockBalances
            .Where(b => b.StockItemId == id)
            .SumAsync(b => (long?)b.Quantity, cancellationToken) ?? 0;

        if (kalanBakiye != 0)
            // Miktar binde tutuluyor (1.000 = 1 birim); mesajda okunur hâle çevriliyor.
            return CatalogResult.Blocked(
                $"Bu kartta {(kalanBakiye / 1000m):0.###} birim stok görünüyor, silinemez. "
                + "Önce çıkış yapın; kullanımdan kaldırmak için pasife alın.");

        db.StockItems.Remove(item);
        await db.SaveChangesAsync(cancellationToken);
        return CatalogResult.Ok;
    }
}
