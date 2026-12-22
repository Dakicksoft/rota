using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Inventory;

namespace Rota.Infrastructure.Reporting;

internal sealed class StockMovementRow
{
    public Guid MovementId { get; set; }
    public StockMovementType Type { get; set; }
    public StockCategory Category { get; set; }
    public string? ItemName { get; set; }
    public string? ItemCode { get; set; }
    public string? WarehouseName { get; set; }
    public Guid StockItemId { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? Value { get; set; }
    public DateTime? MovementDate { get; set; }
}

internal sealed class PurchaseOrderRow
{
    public Guid OrderId { get; set; }
    public PurchaseOrderStatus Status { get; set; }
    public string? VendorName { get; set; }
    public string? WarehouseName { get; set; }
    public string? Currency { get; set; }
    public string? Matching { get; set; }
    public Guid VendorId { get; set; }
    public decimal? Total { get; set; }
    public decimal? Subtotal { get; set; }
    public decimal? TaxTotal { get; set; }
    public DateTime? OrderDate { get; set; }
    public DateTime? ExpectedOn { get; set; }
    public DateTime? MatchedAt { get; set; }
}

internal sealed class StoreOrderRow
{
    public Guid CheckoutId { get; set; }
    public CheckoutStatus Status { get; set; }
    public string? StoreName { get; set; }
    public string? Currency { get; set; }
    public string? Fulfilment { get; set; }
    public string? Payment { get; set; }
    public Guid? CustomerId { get; set; }
    public decimal? Amount { get; set; }
    public decimal? Subtotal { get; set; }
    public decimal? DeliveryFee { get; set; }
    public decimal? Tip { get; set; }
    public DateTime? Created { get; set; }
    public DateTime? CapturedAt { get; set; }
}

/// <summary>Depo, satın alma ve mağaza veri kümeleri.</summary>
internal static class InventoryDatasets
{
    public static IEnumerable<ReportDatasetBase> All()
    {
        yield return StockMovements();
        yield return PurchaseOrders();
        yield return StoreOrders();
    }

    private static ReportDatasetBase StockMovements() => new ReportDataset<StockMovementRow>(
        key: "stockMovements",
        label: "Stok hareketleri",
        description: "Depo stok hareketleri; hareket türü, malzeme, depo, miktar ve değer (kuruş). " +
                     "Miktarlar binde tutulur, gösterimde 1000'e bölünür.",
        requiredPermission: Permissions.InventoryListStock,
        source: db =>
            from m in db.StockMovements.AsNoTracking()
            from item in db.StockItems.Where(i => i.Id == m.StockItemId).DefaultIfEmpty()
            from warehouse in db.Warehouses.Where(w => w.Id == m.WarehouseId).DefaultIfEmpty()
            select new StockMovementRow
            {
                MovementId = m.Id,
                Type = m.Type,
                Category = item.Category,
                ItemName = item.Name,
                ItemCode = item.Code,
                WarehouseName = warehouse.Name,
                StockItemId = m.StockItemId,
                Quantity = m.Quantity,
                Value = m.Value,
                MovementDate = m.MovementDate.ToDateTime(TimeOnly.MinValue),
            },
        dimensions:
        [
            Dim.Enum<StockMovementRow, StockMovementType>("type", "Hareket türü", r => r.Type, ReportLabels.Movement),
            Dim.Enum<StockMovementRow, StockCategory>("category", "Malzeme grubu", r => r.Category, ReportLabels.StockGroup),
            Dim.Text<StockMovementRow>("itemName", "Malzeme", r => r.ItemName),
            Dim.Text<StockMovementRow>("itemCode", "Malzeme kodu", r => r.ItemCode),
            Dim.Text<StockMovementRow>("warehouseName", "Depo", r => r.WarehouseName),
            Dim.Date<StockMovementRow>("movementDate", "Hareket tarihi", r => r.MovementDate),
        ],
        measures:
        [
            Measure.Sum<StockMovementRow>("quantityTotal", "Toplam miktar", r => r.Quantity, ReportValueKind.Quantity),
            Measure.Sum<StockMovementRow>("valueTotal", "Toplam değer", r => r.Value, ReportValueKind.Money),
            Measure.Count("movementCount", "Hareket sayısı"),
            Measure.Distinct<StockMovementRow, Guid>("itemCount", "Malzeme çeşidi", r => r.StockItemId),
        ],
        defaultDateField: "movementDate",
        defaultMeasure: "valueTotal");

    private static ReportDatasetBase PurchaseOrders() => new ReportDataset<PurchaseOrderRow>(
        key: "purchaseOrders",
        label: "Satın alma siparişleri",
        description: "Tedarikçi siparişleri; durum, tedarikçi, depo, tutar (kuruş) ve fatura eşleştirme durumu.",
        requiredPermission: Permissions.InventoryListStock,
        source: db =>
            from p in db.PurchaseOrders.AsNoTracking()
            from warehouse in db.Warehouses.Where(w => w.Id == p.WarehouseId).DefaultIfEmpty()
            select new PurchaseOrderRow
            {
                OrderId = p.Id,
                Status = p.Status,
                VendorName = p.VendorName,
                WarehouseName = warehouse.Name,
                Currency = p.Currency,
                Matching = p.MatchedAt == null ? "Eşleşmedi" : "Eşleşti",
                VendorId = p.VendorId,
                Total = p.Total,
                Subtotal = p.Subtotal,
                TaxTotal = p.TaxTotal,
                OrderDate = p.OrderDate.ToDateTime(TimeOnly.MinValue),
                ExpectedOn = p.ExpectedOn.HasValue ? p.ExpectedOn.Value.ToDateTime(TimeOnly.MinValue) : (DateTime?)null,
                MatchedAt = p.MatchedAt,
            },
        dimensions:
        [
            Dim.Enum<PurchaseOrderRow, PurchaseOrderStatus>("status", "Sipariş durumu", r => r.Status, ReportLabels.Purchase),
            Dim.Text<PurchaseOrderRow>("vendorName", "Tedarikçi", r => r.VendorName),
            Dim.Text<PurchaseOrderRow>("warehouseName", "Depo", r => r.WarehouseName),
            Dim.Text<PurchaseOrderRow>("currency", "Para birimi", r => r.Currency),
            Dim.Flag<PurchaseOrderRow>("matching", "Fatura eşleştirme", r => r.Matching, ["Eşleşti", "Eşleşmedi"]),
            Dim.Date<PurchaseOrderRow>("orderDate", "Sipariş tarihi", r => r.OrderDate),
            Dim.Date<PurchaseOrderRow>("expectedOn", "Beklenen teslim", r => r.ExpectedOn),
        ],
        measures:
        [
            Measure.Sum<PurchaseOrderRow>("purchaseTotal", "Toplam tutar", r => r.Total, ReportValueKind.Money),
            Measure.Count("purchaseCount", "Sipariş sayısı"),
            Measure.Distinct<PurchaseOrderRow, Guid>("vendorCount", "Tedarikçi sayısı", r => r.VendorId),
        ],
        defaultDateField: "orderDate",
        defaultMeasure: "purchaseTotal");

    private static ReportDatasetBase StoreOrders() => new ReportDataset<StoreOrderRow>(
        key: "storeOrders",
        label: "Mağaza siparişleri",
        description: "E-ticaret ödeme oturumları; durum, mağaza, tutar, teslimat ücreti ve bahşiş (kuruş). " +
                     "Mağaza cirosu ve dönüşüm soruları için.",
        requiredPermission: Permissions.StorefrontViewAnalytics,
        source: db =>
            from c in db.Checkouts.AsNoTracking()
            from store in db.Stores.Where(s => s.Id == c.StoreId).DefaultIfEmpty()
            select new StoreOrderRow
            {
                CheckoutId = c.Id,
                Status = c.Status,
                StoreName = store.Name,
                Currency = c.Currency,
                Fulfilment = c.IsPickup ? "Mağazadan teslim" : "Adrese teslim",
                Payment = c.IsCod ? "Kapıda ödeme" : "Online ödeme",
                CustomerId = c.CustomerId,
                Amount = c.Amount,
                Subtotal = c.Subtotal,
                DeliveryFee = c.DeliveryFee,
                Tip = c.Tip,
                Created = c.Created,
                CapturedAt = c.CapturedAt,
            },
        dimensions:
        [
            Dim.Enum<StoreOrderRow, CheckoutStatus>("status", "Ödeme durumu", r => r.Status, ReportLabels.Checkout),
            Dim.Text<StoreOrderRow>("storeName", "Mağaza", r => r.StoreName),
            Dim.Text<StoreOrderRow>("currency", "Para birimi", r => r.Currency),
            Dim.Flag<StoreOrderRow>("fulfilment", "Teslim şekli", r => r.Fulfilment,
                ["Adrese teslim", "Mağazadan teslim"]),
            Dim.Flag<StoreOrderRow>("payment", "Ödeme şekli", r => r.Payment, ["Online ödeme", "Kapıda ödeme"]),
            Dim.Date<StoreOrderRow>("created", "Oluşturulma", r => r.Created),
            Dim.Date<StoreOrderRow>("capturedAt", "Tahsil zamanı", r => r.CapturedAt),
        ],
        measures:
        [
            Measure.Sum<StoreOrderRow>("storeRevenue", "Toplam tutar", r => r.Amount, ReportValueKind.Money),
            Measure.Count("storeOrderCount", "Sipariş sayısı"),
            Measure.Avg<StoreOrderRow>("basketAvg", "Ortalama sepet", r => r.Amount, ReportValueKind.Money),
            Measure.Sum<StoreOrderRow>("deliveryTotal", "Teslimat ücreti", r => r.DeliveryFee, ReportValueKind.Money),
            Measure.Distinct<StoreOrderRow, Guid?>("customerCount", "Müşteri sayısı", r => r.CustomerId),
        ],
        defaultDateField: "created",
        defaultMeasure: "storeRevenue");
}
