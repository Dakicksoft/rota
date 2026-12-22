using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Inventory;

namespace Rota.Infrastructure.Inventory;

/// <summary>
/// Depo hareketleri ve stok muhasebesi. Değerleme <see cref="StockValuation"/> içinde;
/// burası kaydı ve yevmiyeyi yönetir.
/// </summary>
public sealed class InventoryService(
    IApplicationDbContext db, ILedgerService ledger, IDateTime dateTime) : IInventoryService
{
    private const string SourceTypeName = "stock";

    public async Task<Warehouse> CreateWarehouseAsync(
        string code, string name, Guid? parentId = null, Guid? placeId = null,
        CancellationToken ct = default)
    {
        var warehouse = Warehouse.Create(code, name, parentId, placeId);

        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync(ct);

        return warehouse;
    }

    public async Task<StockItem> CreateItemAsync(
        string code, string name, StockCategory category, string unit = "adet",
        long? reorderLevel = null, Guid? preferredVendorId = null, string? barcode = null,
        CancellationToken ct = default)
    {
        var item = StockItem.Create(code, name, category, unit, reorderLevel,
            preferredVendorId, barcode);

        db.StockItems.Add(item);
        await db.SaveChangesAsync(ct);

        return item;
    }

    public async Task<StockResult> ReceiveAsync(
        Guid stockItemId, Guid warehouseId, long quantity, long unitCost,
        StockMovementType type = StockMovementType.Purchase, DateOnly? date = null,
        Guid? sourceId = null, string? sourceType = null, string? reference = null,
        CancellationToken ct = default)
    {
        if (quantity <= 0) return StockResult.Fail("Miktar sıfırdan büyük olmalı.");

        var item = await db.StockItems.FirstOrDefaultAsync(i => i.Id == stockItemId, ct);
        if (item is null) return StockResult.Fail("Stok kartı bulunamadı.");

        if (!await WarehouseExistsAsync(warehouseId, ct))
            return StockResult.Fail("Depo bulunamadı.");

        var effect = StockValuation.Receive(item.Position, quantity, unitCost);
        var movementDate = date ?? Today();

        item.Apply(effect);
        await AdjustBalanceAsync(stockItemId, warehouseId, quantity, ct);

        db.StockMovements.Add(StockMovement.Create(
            stockItemId, warehouseId, type, effect, unitCost, movementDate,
            sourceId, sourceType, reference));

        // Stok bir varlıktır: alınan malzeme doğrudan giderleşirse depodaki değer
        // bilançoda görünmez.
        if (effect.ValueChange > 0)
            await PostAsync(item.LedgerAccountCode, ChartOfAccounts.AccountsPayable,
                effect.ValueChange, $"{item.Code} girişi", movementDate, item.Id, ct);

        await db.SaveChangesAsync(ct);
        return StockResult.Ok;
    }

    public async Task<StockResult> IssueAsync(
        Guid stockItemId, Guid warehouseId, long quantity,
        StockMovementType type = StockMovementType.Issue, DateOnly? date = null,
        Guid? sourceId = null, string? sourceType = null, string? reference = null,
        CancellationToken ct = default)
    {
        if (quantity <= 0) return StockResult.Fail("Miktar sıfırdan büyük olmalı.");

        var item = await db.StockItems.FirstOrDefaultAsync(i => i.Id == stockItemId, ct);
        if (item is null) return StockResult.Fail("Stok kartı bulunamadı.");

        var balance = await db.StockBalances
            .FirstOrDefaultAsync(b => b.StockItemId == stockItemId && b.WarehouseId == warehouseId, ct);

        // Depo bazında kontrol şart: toplam yetse bile o depoda olmayan mal çıkamaz.
        if (balance is null || balance.Quantity < quantity)
            return StockResult.Fail(
                $"Bu depoda {StockValuation.Format(balance?.Quantity ?? 0)} {item.Unit} var; "
                + $"{StockValuation.Format(quantity)} çıkış yapılamaz.");

        var unitCost = item.UnitCost;
        var effect = StockValuation.Issue(item.Position, quantity);
        var movementDate = date ?? Today();

        item.Apply(effect);
        balance.Adjust(-quantity);

        db.StockMovements.Add(StockMovement.Create(
            stockItemId, warehouseId, type, effect, unitCost, movementDate,
            sourceId, sourceType, reference));

        if (effect.CostOfIssue > 0)
            await PostAsync(item.ExpenseAccountCode, item.LedgerAccountCode,
                effect.CostOfIssue, $"{item.Code} çıkışı", movementDate, item.Id, ct);

        await db.SaveChangesAsync(ct);
        return StockResult.Ok;
    }

    public async Task<StockResult> ReverseReceiptAsync(
        Guid stockItemId, Guid warehouseId, long quantity, DateOnly? date = null,
        Guid? sourceId = null, string? sourceType = null, string? reference = null,
        CancellationToken ct = default)
    {
        if (quantity <= 0) return StockResult.Fail("Miktar sıfırdan büyük olmalı.");

        var item = await db.StockItems.FirstOrDefaultAsync(i => i.Id == stockItemId, ct);
        if (item is null) return StockResult.Fail("Stok kartı bulunamadı.");

        var balance = await db.StockBalances
            .FirstOrDefaultAsync(b => b.StockItemId == stockItemId && b.WarehouseId == warehouseId, ct);

        if (balance is null || balance.Quantity < quantity)
            return StockResult.Fail(
                $"Bu depoda {StockValuation.Format(balance?.Quantity ?? 0)} {item.Unit} var; "
                + $"{StockValuation.Format(quantity)} geri alınamaz.");

        var unitCost = item.UnitCost;
        var effect = StockValuation.Issue(item.Position, quantity);
        var movementDate = date ?? Today();

        item.Apply(effect);
        balance.Adjust(-quantity);

        db.StockMovements.Add(StockMovement.Create(
            stockItemId, warehouseId, StockMovementType.ReceiptReversal, effect, unitCost,
            movementDate, sourceId, sourceType, reference));

        // İktisap kaydının tersi: satıcı borcu azalır, stok değeri düşer. Giderleştirmek
        // yanlış olurdu — mal kullanılmadı, hiç girmemiş sayılıyor.
        if (effect.CostOfIssue > 0)
            await PostAsync(ChartOfAccounts.AccountsPayable, item.LedgerAccountCode,
                effect.CostOfIssue, $"{item.Code} mal kabul iptali", movementDate, item.Id, ct);

        await db.SaveChangesAsync(ct);
        return StockResult.Ok;
    }

    public async Task<StockResult> TransferAsync(
        Guid stockItemId, Guid fromWarehouseId, Guid toWarehouseId, long quantity,
        DateOnly? date = null, CancellationToken ct = default)
    {
        if (fromWarehouseId == toWarehouseId)
            return StockResult.Fail("Kaynak ve hedef depo aynı olamaz.");

        if (quantity <= 0) return StockResult.Fail("Miktar sıfırdan büyük olmalı.");

        var item = await db.StockItems.FirstOrDefaultAsync(i => i.Id == stockItemId, ct);
        if (item is null) return StockResult.Fail("Stok kartı bulunamadı.");

        if (!await WarehouseExistsAsync(toWarehouseId, ct))
            return StockResult.Fail("Hedef depo bulunamadı.");

        var source = await db.StockBalances
            .FirstOrDefaultAsync(b => b.StockItemId == stockItemId && b.WarehouseId == fromWarehouseId, ct);

        if (source is null || source.Quantity < quantity)
            return StockResult.Fail(
                $"Kaynak depoda {StockValuation.Format(source?.Quantity ?? 0)} {item.Unit} var.");

        var movementDate = date ?? Today();
        var unitCost = item.UnitCost;

        source.Adjust(-quantity);
        await AdjustBalanceAsync(stockItemId, toWarehouseId, quantity, ct);

        // Toplam miktar ve değer değişmez; kart etkilenmez, yalnızca dağılım değişir.
        var position = item.Position;
        var neutral = new StockEffect(position, position, 0, 0);

        db.StockMovements.Add(StockMovement.Create(
            stockItemId, fromWarehouseId, StockMovementType.TransferOut,
            neutral with { QuantityChange = -quantity }, unitCost, movementDate));

        db.StockMovements.Add(StockMovement.Create(
            stockItemId, toWarehouseId, StockMovementType.TransferIn,
            neutral with { QuantityChange = quantity }, unitCost, movementDate));

        await db.SaveChangesAsync(ct);
        return StockResult.Ok;
    }

    public async Task<StockResult> CountAsync(
        Guid stockItemId, Guid warehouseId, long countedQuantity, DateOnly? date = null,
        string? notes = null, CancellationToken ct = default)
    {
        if (countedQuantity < 0) return StockResult.Fail("Sayım miktarı eksi olamaz.");

        var item = await db.StockItems.FirstOrDefaultAsync(i => i.Id == stockItemId, ct);
        if (item is null) return StockResult.Fail("Stok kartı bulunamadı.");

        var balance = await db.StockBalances
            .FirstOrDefaultAsync(b => b.StockItemId == stockItemId && b.WarehouseId == warehouseId, ct);

        var current = balance?.Quantity ?? 0;
        var difference = countedQuantity - current;

        if (difference == 0) return StockResult.Ok;

        var movementDate = date ?? Today();

        return difference > 0
            ? await ReceiveAsync(stockItemId, warehouseId, difference, item.UnitCost,
                StockMovementType.CountSurplus, movementDate, reference: notes, ct: ct)
            : await IssueAsync(stockItemId, warehouseId, -difference,
                StockMovementType.CountShortage, movementDate, reference: notes, ct: ct);
    }

    public async Task<IReadOnlyList<StockOnHand>> OnHandAsync(
        Guid? warehouseId = null, bool reorderOnly = false, CancellationToken ct = default)
    {
        var items = await db.StockItems.AsNoTracking()
            .Where(i => i.IsActive)
            .OrderBy(i => i.Code)
            .ToListAsync(ct);

        if (items.Count == 0) return [];

        var itemIds = items.Select(i => i.Id).ToList();

        var balances = await db.StockBalances.AsNoTracking()
            .Where(b => itemIds.Contains(b.StockItemId) && b.Quantity != 0)
            .ToListAsync(ct);

        var warehouses = await db.Warehouses.AsNoTracking()
            .ToDictionaryAsync(w => w.Id, w => w.Code, ct);

        var result = items
            .Where(i => !reorderOnly || i.NeedsReorder)
            .Select(i => new StockOnHand(
                i.Id, i.Code, i.Name, i.Unit, i.Quantity, i.UnitCost, i.TotalValue,
                i.NeedsReorder,
                balances
                    .Where(b => b.StockItemId == i.Id
                                && (warehouseId is null || b.WarehouseId == warehouseId))
                    .Select(b => (b.WarehouseId, warehouses.GetValueOrDefault(b.WarehouseId, "—"),
                        b.Quantity))
                    .ToList(),
                i.ReorderLevel, i.IsActive))
            .ToList();

        // Belirli bir depo istendiyse o depoda hiç bulunmayan kalem listede yer almaz.
        return warehouseId is null
            ? result
            : result.Where(r => r.ByWarehouse.Count > 0).ToList();
    }

    public async Task<IReadOnlyList<StockMovement>> MovementsAsync(
        Guid stockItemId, DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default)
    {
        var query = db.StockMovements.AsNoTracking().Where(m => m.StockItemId == stockItemId);

        if (from is { } start) query = query.Where(m => m.MovementDate >= start);
        if (to is { } end) query = query.Where(m => m.MovementDate <= end);

        return await query
            .OrderByDescending(m => m.MovementDate).ThenByDescending(m => m.Created)
            .ToListAsync(ct);
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    private async Task AdjustBalanceAsync(
        Guid stockItemId, Guid warehouseId, long change, CancellationToken ct)
    {
        var balance = await db.StockBalances
            .FirstOrDefaultAsync(b => b.StockItemId == stockItemId && b.WarehouseId == warehouseId, ct);

        if (balance is null)
        {
            db.StockBalances.Add(StockBalance.Create(stockItemId, warehouseId, change));
            return;
        }

        balance.Adjust(change);
    }

    private Task<bool> WarehouseExistsAsync(Guid warehouseId, CancellationToken ct) =>
        db.Warehouses.AnyAsync(w => w.Id == warehouseId, ct);

    private Task PostAsync(
        string debit, string credit, long amount, string description, DateOnly date,
        Guid sourceId, CancellationToken ct) =>
        ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            debit, credit, amount, description, JournalEntryType.General, date,
            "TRY", null, sourceId, SourceTypeName), ct);

    private DateOnly Today() => DateOnly.FromDateTime(dateTime.Now);
}
