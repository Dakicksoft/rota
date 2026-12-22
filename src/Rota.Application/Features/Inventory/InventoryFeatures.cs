using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Inventory;

namespace Rota.Application.Features.Inventory;

public sealed record WarehouseDto(
    Guid Id, string Code, string Name, Guid? ParentId, bool IsActive, int ItemCount);

public sealed record WarehouseQuantityDto(Guid WarehouseId, string WarehouseCode, long Quantity);

public sealed record StockOnHandDto(
    Guid StockItemId, string Code, string Name, string Unit, long TotalQuantity,
    long UnitCost, long TotalValue, bool NeedsReorder, List<WarehouseQuantityDto> ByWarehouse,
    long? ReorderLevel = null, bool IsActive = true);

public sealed record StockMovementDto(
    Guid Id, string Type, string TypeLabel, Guid WarehouseId, string WarehouseCode,
    long Quantity, long UnitCost, long Value, long BalanceAfter, DateOnly MovementDate,
    string? Reference);

public sealed record InventoryOverviewDto(
    int ItemCount, int WarehouseCount, long TotalValue, int ReorderCount,
    List<StockOnHandDto> Items);

// ── Görünüm ──────────────────────────────────────────────────────────────────
public sealed record GetInventoryQuery(Guid? WarehouseId = null, bool ReorderOnly = false)
    : IRequest<InventoryOverviewDto>;

internal sealed class GetInventoryHandler(IApplicationDbContext db, IInventoryService inventory)
    : IRequestHandler<GetInventoryQuery, InventoryOverviewDto>
{
    public async ValueTask<InventoryOverviewDto> Handle(
        GetInventoryQuery request, CancellationToken cancellationToken)
    {
        var onHand = await inventory.OnHandAsync(
            request.WarehouseId, request.ReorderOnly, cancellationToken);

        var warehouseCount = await db.Warehouses.AsNoTracking()
            .CountAsync(w => w.IsActive, cancellationToken);

        return new InventoryOverviewDto(
            onHand.Count, warehouseCount, onHand.Sum(i => i.TotalValue),
            onHand.Count(i => i.NeedsReorder),
            onHand.Select(Map).ToList());
    }

    internal static StockOnHandDto Map(StockOnHand item) => new(
        item.StockItemId, item.Code, item.Name, item.Unit, item.TotalQuantity,
        item.UnitCost, item.TotalValue, item.NeedsReorder,
        item.ByWarehouse.Select(w => new WarehouseQuantityDto(
            w.WarehouseId, w.WarehouseCode, w.Quantity)).ToList(),
        item.ReorderLevel, item.IsActive);
}

public sealed record GetWarehousesQuery : IRequest<IReadOnlyList<WarehouseDto>>;

internal sealed class GetWarehousesHandler(IApplicationDbContext db)
    : IRequestHandler<GetWarehousesQuery, IReadOnlyList<WarehouseDto>>
{
    public async ValueTask<IReadOnlyList<WarehouseDto>> Handle(
        GetWarehousesQuery request, CancellationToken cancellationToken)
    {
        var warehouses = await db.Warehouses.AsNoTracking()
            .OrderBy(w => w.Code).ToListAsync(cancellationToken);

        var counts = await db.StockBalances.AsNoTracking()
            .Where(b => b.Quantity != 0)
            .GroupBy(b => b.WarehouseId)
            .Select(g => new { WarehouseId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.WarehouseId, x => x.Count, cancellationToken);

        return warehouses.Select(w => new WarehouseDto(
            w.Id, w.Code, w.Name, w.ParentId, w.IsActive,
            counts.GetValueOrDefault(w.Id))).ToList();
    }
}

public sealed record GetStockMovementsQuery(Guid StockItemId, DateOnly? From = null, DateOnly? To = null)
    : IRequest<IReadOnlyList<StockMovementDto>>;

internal sealed class GetStockMovementsHandler(IApplicationDbContext db, IInventoryService inventory)
    : IRequestHandler<GetStockMovementsQuery, IReadOnlyList<StockMovementDto>>
{
    public async ValueTask<IReadOnlyList<StockMovementDto>> Handle(
        GetStockMovementsQuery request, CancellationToken cancellationToken)
    {
        var movements = await inventory.MovementsAsync(
            request.StockItemId, request.From, request.To, cancellationToken);

        if (movements.Count == 0) return [];

        var codes = await db.Warehouses.AsNoTracking()
            .ToDictionaryAsync(w => w.Id, w => w.Code, cancellationToken);

        return movements.Select(m => new StockMovementDto(
            m.Id, m.Type.ToString(), StockValuation.Label(m.Type), m.WarehouseId,
            codes.GetValueOrDefault(m.WarehouseId, "—"), m.Quantity, m.UnitCost, m.Value,
            m.BalanceAfter, m.MovementDate, m.Reference)).ToList();
    }
}

// ── Komutlar ─────────────────────────────────────────────────────────────────
public sealed record CreateWarehouseCommand(string Code, string Name, Guid? ParentId = null)
    : IRequest<Guid>;

internal sealed class CreateWarehouseHandler(IInventoryService inventory)
    : IRequestHandler<CreateWarehouseCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateWarehouseCommand request, CancellationToken cancellationToken)
    {
        var warehouse = await inventory.CreateWarehouseAsync(
            request.Code, request.Name, request.ParentId, ct: cancellationToken);

        return warehouse.Id;
    }
}

public sealed record CreateStockItemCommand(
    string Code, string Name, StockCategory Category, string Unit = "adet",
    long? ReorderLevel = null, Guid? PreferredVendorId = null, string? Barcode = null)
    : IRequest<Guid>;

internal sealed class CreateStockItemHandler(IInventoryService inventory)
    : IRequestHandler<CreateStockItemCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateStockItemCommand request, CancellationToken cancellationToken)
    {
        var item = await inventory.CreateItemAsync(
            request.Code, request.Name, request.Category, request.Unit, request.ReorderLevel,
            request.PreferredVendorId, request.Barcode, cancellationToken);

        return item.Id;
    }
}

public sealed record StockMoveCommand(
    string Action, Guid StockItemId, Guid WarehouseId, long Quantity,
    long UnitCost = 0, Guid? ToWarehouseId = null, DateOnly? Date = null, string? Notes = null)
    : IRequest<StockResult>;

internal sealed class StockMoveHandler(IInventoryService inventory)
    : IRequestHandler<StockMoveCommand, StockResult>
{
    public async ValueTask<StockResult> Handle(StockMoveCommand request, CancellationToken cancellationToken) =>
        request.Action.ToLowerInvariant() switch
        {
            "receive" => await inventory.ReceiveAsync(
                request.StockItemId, request.WarehouseId, request.Quantity, request.UnitCost,
                date: request.Date, ct: cancellationToken),

            "issue" => await inventory.IssueAsync(
                request.StockItemId, request.WarehouseId, request.Quantity,
                date: request.Date, ct: cancellationToken),

            "transfer" => request.ToWarehouseId is { } target
                ? await inventory.TransferAsync(
                    request.StockItemId, request.WarehouseId, target, request.Quantity,
                    request.Date, cancellationToken)
                : StockResult.Fail("Hedef depo gerekli."),

            "count" => await inventory.CountAsync(
                request.StockItemId, request.WarehouseId, request.Quantity,
                request.Date, request.Notes, cancellationToken),

            _ => StockResult.Fail($"Bilinmeyen işlem: {request.Action}"),
        };
}
