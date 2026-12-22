using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Depo ve stok ─────────────────────────────────────────────────────────────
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

public sealed class InventoryClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/inventory";

    /// <summary>Miktar binde tutulur: 1.000 = 1 birim.</summary>
    public const int QuantityScale = 1_000;

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<InventoryOverviewDto?> GetAsync(
        Guid? warehouseId = null, bool reorderOnly = false, CancellationToken ct = default)
    {
        var url = $"{Root}/?reorderOnly={reorderOnly.ToString().ToLowerInvariant()}"
                  + (warehouseId is { } id ? $"&warehouseId={id}" : "");

        return await Http.GetFromJsonAsync<InventoryOverviewDto>(url, ct);
    }

    public async Task<List<WarehouseDto>?> GetWarehousesAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<WarehouseDto>>($"{Root}/warehouses", ct);

    public async Task<List<StockMovementDto>?> GetMovementsAsync(
        Guid stockItemId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<StockMovementDto>>(
            $"{Root}/items/{stockItemId}/movements", ct);

    public async Task<bool> CreateWarehouseAsync(
        string code, string name, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/warehouses",
            new { code, name, parentId = (Guid?)null }, ct)).IsSuccessStatusCode;

    public async Task<bool> CreateItemAsync(
        string code, string name, string category, string unit, long? reorderLevel,
        CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/items", new
        {
            code, name, category, unit, reorderLevel,
            preferredVendorId = (Guid?)null, barcode = (string?)null,
        }, ct)).IsSuccessStatusCode;

    // ── Tanım kartları: düzenle, pasife al, sil ──────────────────────────────
    // Silme yumuşak (kayıt kalır, süzülür), ama içinde mal duran depo ya da bakiyesi
    // sıfır olmayan kart 409 ile reddediliyor — mesajı yalnızca sunucu biliyor.

    public async Task<bool> UpdateWarehouseAsync(
        Guid id, string name, string? notes = null, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"{Root}/warehouses/{id}",
            new { name, placeId = (Guid?)null, notes }, ct)).IsSuccessStatusCode;

    public async Task<bool> SetWarehouseActiveAsync(Guid id, bool active, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/warehouses/{id}/active", new { active }, ct)).IsSuccessStatusCode;

    public Task<(bool Ok, string? Error)> DeleteWarehouseAsync(Guid id, CancellationToken ct = default) =>
        DeleteAsync($"{Root}/warehouses/{id}", "Depo silinemedi.", ct);

    public async Task<bool> UpdateItemAsync(
        Guid id, string name, string unit, long? reorderLevel, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"{Root}/items/{id}",
            new { name, unit, reorderLevel, preferredVendorId = (Guid?)null }, ct)).IsSuccessStatusCode;

    public async Task<bool> SetItemActiveAsync(Guid id, bool active, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/items/{id}/active", new { active }, ct)).IsSuccessStatusCode;

    public Task<(bool Ok, string? Error)> DeleteItemAsync(Guid id, CancellationToken ct = default) =>
        DeleteAsync($"{Root}/items/{id}", "Stok kartı silinemedi.", ct);

    private async Task<(bool Ok, string? Error)> DeleteAsync(string url, string fallback, CancellationToken ct)
    {
        var response = await Http.DeleteAsync(url, ct);

        if (response.IsSuccessStatusCode) return (true, null);

        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
            return (false, problem?.GetValueOrDefault("error") ?? fallback);
        }

        return (false, fallback);
    }

    /// <summary>İşlem: receive | issue | transfer | count</summary>
    public async Task<string?> MoveAsync(
        string action, Guid stockItemId, Guid warehouseId, long quantity,
        long unitCost = 0, Guid? toWarehouseId = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"{Root}/{action}", new
        {
            stockItemId, warehouseId, quantity, unitCost, toWarehouseId,
            date = (DateOnly?)null, notes = (string?)null,
        }, ct);

        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}

// ── Satın alma ───────────────────────────────────────────────────────────────
public sealed record PurchaseLineDto(
    Guid Id, Guid StockItemId, string Description, long OrderedQuantity,
    long ReceivedQuantity, long OutstandingQuantity, long UnitPrice, decimal TaxRate,
    long LineTotal, bool IsFullyReceived);

public sealed record PurchaseOrderDto(
    Guid Id, string Number, Guid VendorId, string VendorName, Guid WarehouseId,
    DateOnly OrderDate, DateOnly? ExpectedOn, string Status, string StatusLabel,
    long Subtotal, long TaxTotal, long Total, string Currency,
    string? InvoiceNumber, long? InvoicedTotal, string? RejectionReason,
    List<PurchaseLineDto> Lines);

public sealed record MatchDto(
    string Outcome, string OutcomeLabel, bool CanPay, long OrderedTotal, long ReceivedTotal,
    long InvoicedTotal, long Difference, List<string> Findings);

public sealed record ReorderSuggestionDto(
    Guid VendorId, string VendorName, List<StockOnHandDto> Items);

public sealed record GoodsReceiptLineDto(
    Guid Id, Guid PurchaseOrderLineId, string Description, long Quantity, long UnitCost, long Value);

public sealed record GoodsReceiptDto(
    Guid Id, string PublicId, string Number, DateOnly ReceiptDate, string Status,
    string StatusLabel, string? DeliveryNoteNumber, long TotalValue,
    DateTime? ReversedAt, string? ReversalReason, bool CanReverse,
    List<GoodsReceiptLineDto> Lines);

public sealed class PurchasingClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/purchasing";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<PurchaseOrderDto>?> GetOrdersAsync(
        string? status = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<PurchaseOrderDto>>(
            $"{Root}/orders" + (string.IsNullOrWhiteSpace(status) ? "" : $"?status={status}"), ct);

    public async Task<List<ReorderSuggestionDto>?> GetSuggestionsAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<ReorderSuggestionDto>>($"{Root}/reorder-suggestions", ct);

    public async Task<MatchDto?> MatchAsync(
        Guid orderId, long invoicedTotal, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<MatchDto>(
            $"{Root}/orders/{orderId}/match?invoicedTotal={invoicedTotal}", ct);

    /// <summary>İşlem: submit | approve | cancel</summary>
    public Task<string?> ActAsync(
        Guid orderId, string action, string? reason = null, CancellationToken ct = default) =>
        PostAsync($"{Root}/orders/{orderId}/{action}", new { reason }, ct);

    public Task<string?> ReceiveAsync(
        Guid orderId, List<(Guid LineId, long Quantity)> lines,
        string? deliveryNoteNumber = null, CancellationToken ct = default) =>
        PostAsync($"{Root}/orders/{orderId}/receive", new
        {
            lines = lines.Select(l => new { lineId = l.LineId, quantity = l.Quantity }),
            date = (DateOnly?)null,
            deliveryNoteNumber,
        }, ct);

    public async Task<List<GoodsReceiptDto>?> GetReceiptsAsync(
        Guid orderId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<GoodsReceiptDto>>($"{Root}/orders/{orderId}/receipts", ct);

    public Task<string?> ReverseReceiptAsync(
        Guid receiptId, string reason, CancellationToken ct = default) =>
        PostAsync($"{Root}/receipts/{receiptId}/reverse", new { reason }, ct);

    public Task<string?> AttachInvoiceAsync(
        Guid orderId, string invoiceNumber, long invoicedTotal, CancellationToken ct = default) =>
        PostAsync($"{Root}/orders/{orderId}/invoice",
            new { invoiceNumber, invoicedTotal, tolerance = (decimal?)null }, ct);

    private async Task<string?> PostAsync(string url, object body, CancellationToken ct)
    {
        var response = await Http.PostAsJsonAsync(url, body, ct);
        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}
