using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Inventory;

namespace Rota.Infrastructure.Inventory;

/// <summary>
/// Satın alma siparişi, mal kabul ve üçlü eşleştirme. Eşleştirme mantığı
/// <see cref="ThreeWayMatch"/> içinde.
/// </summary>
public sealed class PurchasingService(
    IApplicationDbContext db, IInventoryService inventory, INumberSequenceService numbers,
    IDateTime dateTime) : IPurchasingService
{
    public async Task<PurchaseOrder> CreateAsync(
        Guid vendorId, Guid warehouseId, IReadOnlyList<PurchaseLineInput> lines,
        DateOnly? orderDate = null, DateOnly? expectedOn = null, string? notes = null,
        CancellationToken ct = default)
    {
        var vendorName = await db.Vendors.AsNoTracking()
            .Where(v => v.Id == vendorId).Select(v => v.Name).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Tedarikçi bulunamadı.");

        var date = orderDate ?? Today();

        var order = PurchaseOrder.Create(
            await NextNumberAsync(date, ct), vendorId, vendorName, warehouseId, date,
            expectedOn, notes: notes);

        db.PurchaseOrders.Add(order);

        var records = lines.Select((line, index) => PurchaseOrderLine.Create(
            order.Id, line.StockItemId, line.Description, line.Quantity, line.UnitPrice,
            line.TaxRate, index)).ToList();

        db.PurchaseOrderLines.AddRange(records);
        order.Recalculate(records);

        await db.SaveChangesAsync(ct);
        return order;
    }

    public async Task<PurchaseResult> SubmitAsync(Guid orderId, CancellationToken ct = default)
    {
        var order = await FindAsync(orderId, ct);
        if (order is null) return PurchaseResult.Fail("Sipariş bulunamadı.");

        if (!order.Submit())
            return PurchaseResult.Fail(order.Total <= 0
                ? "Tutarsız sipariş onaya gönderilemez."
                : $"'{PurchaseOrder.Label(order.Status)}' durumundaki sipariş gönderilemez.");

        await db.SaveChangesAsync(ct);
        return PurchaseResult.Ok;
    }

    public async Task<PurchaseResult> ApproveAsync(Guid orderId, CancellationToken ct = default)
    {
        var order = await FindAsync(orderId, ct);
        if (order is null) return PurchaseResult.Fail("Sipariş bulunamadı.");

        if (!order.Approve())
            return PurchaseResult.Fail(
                $"'{PurchaseOrder.Label(order.Status)}' durumundaki sipariş onaylanamaz.");

        await db.SaveChangesAsync(ct);
        return PurchaseResult.Ok;
    }

    public async Task<PurchaseResult> CancelAsync(
        Guid orderId, string reason, CancellationToken ct = default)
    {
        var order = await FindAsync(orderId, ct);
        if (order is null) return PurchaseResult.Fail("Sipariş bulunamadı.");

        if (!order.Cancel(reason))
            return PurchaseResult.Fail(
                "Malı girmiş sipariş iptal edilemez; tedarikçiye iade işleyin.");

        await db.SaveChangesAsync(ct);
        return PurchaseResult.Ok;
    }

    public async Task<PurchaseResult> ReceiveAsync(
        Guid orderId, IReadOnlyList<ReceiptLineInput> lines, DateOnly? date = null,
        string? deliveryNoteNumber = null, CancellationToken ct = default)
    {
        var order = await FindAsync(orderId, ct);
        if (order is null) return PurchaseResult.Fail("Sipariş bulunamadı.");

        if (order.Status is not (PurchaseOrderStatus.Approved
            or PurchaseOrderStatus.PartiallyReceived))
            return PurchaseResult.Fail(
                $"'{PurchaseOrder.Label(order.Status)}' durumundaki siparişe mal kabul yapılamaz.");

        if (lines.Count == 0) return PurchaseResult.Fail("Kabul edilecek kalem yok.");

        var orderLines = await db.PurchaseOrderLines
            .Where(l => l.PurchaseOrderId == orderId).ToListAsync(ct);

        var receiptDate = date ?? Today();

        // Önce tamamı doğrulanır: yarısı işlenip yarısı reddedilen bir mal kabul,
        // stokla siparişi birbirinden ayırırdı. Aynı satır iki kez gönderilirse
        // kalan miktar iki kez sayılacağı için toplam üzerinden kontrol edilir.
        foreach (var group in lines.GroupBy(l => l.LineId))
        {
            var line = orderLines.FirstOrDefault(l => l.Id == group.Key);
            if (line is null) return PurchaseResult.Fail("Sipariş kalemi bulunamadı.");

            if (group.Any(g => g.Quantity <= 0))
                return PurchaseResult.Fail($"{line.Description}: miktar sıfırdan büyük olmalı.");

            var total = group.Sum(g => g.Quantity);
            if (total > line.OutstandingQuantity)
                return PurchaseResult.Fail(
                    $"{line.Description}: kalan {StockValuation.Format(line.OutstandingQuantity)}, "
                    + $"{StockValuation.Format(total)} kabul edilemez.");
        }

        // Depo ve stok kartı kontrolü burada: stok servisinin ortasında düşen bir
        // doğrulama, işlemin yarısını yazdıktan sonra hata döndürürdü.
        if (!await db.Warehouses.AnyAsync(w => w.Id == order.WarehouseId, ct))
            return PurchaseResult.Fail("Sipariş deposu bulunamadı.");

        await using var transaction = await db.BeginTransactionAsync(ct);

        var receipt = GoodsReceipt.Create(
            await NextReceiptNumberAsync(receiptDate, ct), order.Id, order.WarehouseId,
            receiptDate, deliveryNoteNumber);

        receipt.CompanyId = order.CompanyId;
        db.GoodsReceipts.Add(receipt);

        var receiptLines = new List<GoodsReceiptLine>(lines.Count);
        var sequence = 0;

        foreach (var input in lines)
        {
            var line = orderLines.First(l => l.Id == input.LineId);

            if (!line.Receive(input.Quantity))
                return PurchaseResult.Fail($"{line.Description}: miktar kabul edilemedi.");

            var receiptLine = GoodsReceiptLine.Create(
                receipt.Id, line.Id, line.StockItemId, line.Description,
                input.Quantity, line.UnitPrice, sequence++);

            receiptLine.CompanyId = order.CompanyId;
            receiptLines.Add(receiptLine);

            // Stok girişi mal kabulle aynı işlemde: sipariş kapanıp stok girmemesi
            // aylar sonra sayımda ortaya çıkardı.
            var result = await inventory.ReceiveAsync(
                line.StockItemId, order.WarehouseId, input.Quantity, line.UnitPrice,
                StockMovementType.Purchase, receiptDate, receipt.Id, "goods-receipt",
                receipt.Number, ct);

            if (!result.Success) return PurchaseResult.Fail(result.Error!);
        }

        db.GoodsReceiptLines.AddRange(receiptLines);
        receipt.SetTotal(receiptLines.Sum(l => l.Value));

        order.UpdateReceiptStatus(
            orderLines.All(l => l.IsFullyReceived),
            orderLines.Any(l => l.ReceivedQuantity > 0));

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return PurchaseResult.Received(receipt.Id);
    }

    public async Task<PurchaseResult> ReverseReceiptAsync(
        Guid receiptId, string reason, CancellationToken ct = default)
    {
        var receipt = await db.GoodsReceipts.FirstOrDefaultAsync(r => r.Id == receiptId, ct);
        if (receipt is null) return PurchaseResult.Fail("Mal kabul belgesi bulunamadı.");

        if (!receipt.CanReverse) return PurchaseResult.Fail("Mal kabul zaten iptal edilmiş.");

        var order = await FindAsync(receipt.PurchaseOrderId, ct);
        if (order is null) return PurchaseResult.Fail("Sipariş bulunamadı.");

        if (order.Status == PurchaseOrderStatus.Closed)
            return PurchaseResult.Fail(
                "Faturası eşleşmiş siparişin mal kabulü iptal edilemez; önce faturayı çözün.");

        var receiptLines = await db.GoodsReceiptLines
            .Where(l => l.GoodsReceiptId == receiptId)
            .OrderBy(l => l.Sequence)
            .ToListAsync(ct);

        var orderLines = await db.PurchaseOrderLines
            .Where(l => l.PurchaseOrderId == order.Id).ToListAsync(ct);

        // Giren mal aradan çıkmış olabilir (sarf edilmiş, transfer edilmiş). O hâlde
        // iptal yapılamaz: stok negatife düşer ve gerçekle bağı kopar.
        foreach (var line in receiptLines)
        {
            var balance = await db.StockBalances.AsNoTracking().FirstOrDefaultAsync(
                b => b.StockItemId == line.StockItemId && b.WarehouseId == receipt.WarehouseId, ct);

            if ((balance?.Quantity ?? 0) < line.Quantity)
                return PurchaseResult.Fail(
                    $"{line.Description}: depoda {StockValuation.Format(balance?.Quantity ?? 0)} var, "
                    + $"{StockValuation.Format(line.Quantity)} geri alınamaz. "
                    + "Mal kullanılmışsa iptal yerine tedarikçiye iade işleyin.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        foreach (var line in receiptLines)
        {
            var orderLine = orderLines.FirstOrDefault(l => l.Id == line.PurchaseOrderLineId);

            if (orderLine is null || !orderLine.Unreceive(line.Quantity))
                return PurchaseResult.Fail(
                    $"{line.Description}: sipariş satırındaki teslim miktarı geri alınamadı.");

            var result = await inventory.ReverseReceiptAsync(
                line.StockItemId, receipt.WarehouseId, line.Quantity, Today(),
                receipt.Id, "goods-receipt-reversal", $"{receipt.Number} iptal", ct);

            if (!result.Success) return PurchaseResult.Fail(result.Error!);
        }

        receipt.MarkReversed(reason, dateTime.Now);

        order.UpdateReceiptStatus(
            orderLines.All(l => l.IsFullyReceived),
            orderLines.Any(l => l.ReceivedQuantity > 0));

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return PurchaseResult.Ok;
    }

    public async Task<IReadOnlyList<(GoodsReceipt Receipt, IReadOnlyList<GoodsReceiptLine> Lines)>>
        ReceiptsAsync(Guid orderId, CancellationToken ct = default)
    {
        var receipts = await db.GoodsReceipts.AsNoTracking()
            .Where(r => r.PurchaseOrderId == orderId)
            .OrderByDescending(r => r.ReceiptDate).ThenByDescending(r => r.Created)
            .ToListAsync(ct);

        if (receipts.Count == 0) return [];

        var ids = receipts.Select(r => r.Id).ToList();

        var lines = await db.GoodsReceiptLines.AsNoTracking()
            .Where(l => ids.Contains(l.GoodsReceiptId))
            .OrderBy(l => l.Sequence)
            .ToListAsync(ct);

        return receipts
            .Select(r => (r, (IReadOnlyList<GoodsReceiptLine>)
                lines.Where(l => l.GoodsReceiptId == r.Id).ToList()))
            .ToList();
    }

    public async Task<MatchResultDetail?> MatchAsync(
        Guid orderId, long invoicedTotal, decimal? tolerancePermille = null,
        CancellationToken ct = default)
    {
        var exists = await db.PurchaseOrders.AsNoTracking().AnyAsync(o => o.Id == orderId, ct);
        if (!exists) return null;

        var lines = await db.PurchaseOrderLines.AsNoTracking()
            .Where(l => l.PurchaseOrderId == orderId).ToListAsync(ct);

        return ThreeWayMatch.Evaluate(lines, invoicedTotal,
            tolerancePermille ?? ThreeWayMatch.DefaultTolerancePermille);
    }

    public async Task<PurchaseResult> AttachInvoiceAsync(
        Guid orderId, string invoiceNumber, long invoicedTotal,
        decimal? tolerancePermille = null, CancellationToken ct = default)
    {
        var order = await FindAsync(orderId, ct);
        if (order is null) return PurchaseResult.Fail("Sipariş bulunamadı.");

        var match = await MatchAsync(orderId, invoicedTotal, tolerancePermille, ct);
        if (match is null) return PurchaseResult.Fail("Eşleştirme yapılamadı.");

        // Tolerans dışındaki fark ödemeyi durdurur; fatura elle incelenmeli.
        if (!match.CanPay)
            return PurchaseResult.Fail(
                "Fatura siparişle eşleşmiyor: " + string.Join(" ", match.Findings));

        if (!order.AttachInvoice(invoiceNumber, invoicedTotal, dateTime.Now))
            return PurchaseResult.Fail(
                $"'{PurchaseOrder.Label(order.Status)}' durumundaki siparişe fatura bağlanamaz.");

        await db.SaveChangesAsync(ct);
        return PurchaseResult.Ok;
    }

    public async Task<IReadOnlyList<(PurchaseOrder Order, IReadOnlyList<PurchaseOrderLine> Lines)>>
        ListAsync(PurchaseOrderStatus? status = null, CancellationToken ct = default)
    {
        var query = db.PurchaseOrders.AsNoTracking();
        if (status is { } value) query = query.Where(o => o.Status == value);

        var orders = await query
            .OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Created)
            .ToListAsync(ct);

        if (orders.Count == 0) return [];

        var ids = orders.Select(o => o.Id).ToList();

        var lines = await db.PurchaseOrderLines.AsNoTracking()
            .Where(l => ids.Contains(l.PurchaseOrderId))
            .OrderBy(l => l.Sequence)
            .ToListAsync(ct);

        return orders
            .Select(o => (o, (IReadOnlyList<PurchaseOrderLine>)
                lines.Where(l => l.PurchaseOrderId == o.Id).ToList()))
            .ToList();
    }

    public async Task<IReadOnlyList<(Guid VendorId, string VendorName, IReadOnlyList<StockOnHand> Items)>>
        ReorderSuggestionsAsync(CancellationToken ct = default)
    {
        var needed = await inventory.OnHandAsync(reorderOnly: true, ct: ct);
        if (needed.Count == 0) return [];

        var itemIds = needed.Select(i => i.StockItemId).ToList();

        var vendors = await db.StockItems.AsNoTracking()
            .Where(i => itemIds.Contains(i.Id) && i.PreferredVendorId != null)
            .Select(i => new { i.Id, VendorId = i.PreferredVendorId!.Value })
            .ToListAsync(ct);

        var vendorIds = vendors.Select(v => v.VendorId).Distinct().ToList();

        var names = await db.Vendors.AsNoTracking()
            .Where(v => vendorIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.Name, ct);

        // Tedarikçisi tanımlı olmayan kalem öneriye giremez; kime sipariş verileceği belli değil.
        return vendors
            .GroupBy(v => v.VendorId)
            .Select(g => (g.Key, names.GetValueOrDefault(g.Key, "—"),
                (IReadOnlyList<StockOnHand>)needed
                    .Where(n => g.Any(x => x.Id == n.StockItemId)).ToList()))
            .ToList();
    }

    private Task<PurchaseOrder?> FindAsync(Guid id, CancellationToken ct) =>
        db.PurchaseOrders.FirstOrDefaultAsync(o => o.Id == id, ct);

    private DateOnly Today() => DateOnly.FromDateTime(dateTime.Now);

    private async Task<string> NextNumberAsync(DateOnly date, CancellationToken ct) =>
        DocumentNumbers.PurchaseOrder(date.Year,
            await numbers.NextAsync(NumberSequenceKinds.PurchaseOrder, date.Year, ct));

    private async Task<string> NextReceiptNumberAsync(DateOnly date, CancellationToken ct) =>
        DocumentNumbers.GoodsReceipt(date.Year,
            await numbers.NextAsync(NumberSequenceKinds.GoodsReceipt, date.Year, ct));
}
