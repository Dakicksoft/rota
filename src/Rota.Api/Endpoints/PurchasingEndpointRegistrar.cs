using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Inventory;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Satın alma siparişi, mal kabul ve üçlü eşleştirme uçları.
/// </summary>
public sealed class PurchasingEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/purchasing").WithTags("purchasing").RequireAuthorization();

        group.MapGet("/orders", async (ISender sender, PurchaseOrderStatus? status = null) =>
                TypedResults.Ok(await sender.Send(new GetPurchaseOrdersQuery(status))))
            .RequireAuthorization(Permissions.InventoryListStock)
            .Produces<IReadOnlyList<PurchaseOrderDto>>()
            .WithSummary("Satın alma siparişleri");

        group.MapGet("/reorder-suggestions", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetReorderSuggestionsQuery())))
            .RequireAuthorization(Permissions.InventoryListStock)
            .Produces<IReadOnlyList<ReorderSuggestionDto>>()
            .WithSummary("Kritik seviyedeki kalemler için sipariş önerisi");

        group.MapPost("/orders", async (OrderBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new CreatePurchaseOrderCommand(
                    body.VendorId, body.WarehouseId,
                    body.Lines.Select(l => new PurchaseLineInput(
                        l.StockItemId, l.Description, l.Quantity, l.UnitPrice, l.TaxRate)).ToList(),
                    body.OrderDate, body.ExpectedOn, body.Notes)) }))
            .RequireAuthorization(Permissions.InventoryManageStock)
            .WithSummary("Sipariş oluştur (taslak)");

        foreach (var action in new[] { "submit", "approve", "cancel" })
        {
            var name = action;

            group.MapPost($"/orders/{{id:guid}}/{name}", async (
                    Guid id, ReasonBody? body, ISender sender) =>
                    Respond(await sender.Send(new PurchaseActionCommand(id, name, body?.Reason))))
                .RequireAuthorization(Permissions.InventoryManageStock)
                .WithSummary(name switch
                {
                    "submit" => "Onaya gönder",
                    "approve" => "Onayla",
                    _ => "İptal et",
                });
        }

        group.MapPost("/orders/{id:guid}/receive", async (Guid id, ReceiptBody body, ISender sender) =>
            {
                var result = await sender.Send(new ReceivePurchaseCommand(
                    id, body.Lines.Select(l => new ReceiptLineInput(l.LineId, l.Quantity)).ToList(),
                    body.Date, body.DeliveryNoteNumber));

                return result.Success
                    ? Results.Ok(new { receiptId = result.ReceiptId })
                    : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.InventoryManageStock)
            .WithSummary("Mal kabul — belge keser, sipariş kalemini kapatır ve stoğa girer");

        group.MapGet("/orders/{id:guid}/receipts", async (Guid id, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetGoodsReceiptsQuery(id))))
            .RequireAuthorization(Permissions.InventoryListStock)
            .Produces<IReadOnlyList<GoodsReceiptDto>>()
            .WithSummary("Siparişin mal kabul belgeleri");

        group.MapPost("/receipts/{receiptId:guid}/reverse", async (
                Guid receiptId, ReasonBody body, ISender sender) =>
                Respond(await sender.Send(new ReverseGoodsReceiptCommand(
                    receiptId, body.Reason ?? "Gerekçe belirtilmedi."))))
            .RequireAuthorization(Permissions.InventoryManageStock)
            .WithSummary("Mal kabulü iptal et — stok çıkar, sipariş satırını geri al");

        group.MapGet("/orders/{id:guid}/match", async (
                Guid id, ISender sender, long invoicedTotal, decimal? tolerance = null) =>
                await sender.Send(new MatchInvoiceQuery(id, invoicedTotal, tolerance)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.InventoryListStock)
            .Produces<MatchDto>()
            .WithSummary("Üçlü eşleştirme önizlemesi — kayıt değiştirmez");

        group.MapPost("/orders/{id:guid}/invoice", async (Guid id, InvoiceBody body, ISender sender) =>
                Respond(await sender.Send(new AttachInvoiceCommand(
                    id, body.InvoiceNumber, body.InvoicedTotal, body.Tolerance))))
            .RequireAuthorization(Permissions.InventoryManageStock)
            .WithSummary("Faturayı siparişe bağla (eşleşmezse reddedilir)");
    }

    private static IResult Respond(PurchaseResult result) =>
        result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });

    public sealed record LineBody(
        Guid StockItemId, string Description, long Quantity, long UnitPrice, decimal TaxRate = 0.20m);

    public sealed record OrderBody(
        Guid VendorId, Guid WarehouseId, List<LineBody> Lines, DateOnly? OrderDate = null,
        DateOnly? ExpectedOn = null, string? Notes = null);

    public sealed record ReceiptLineBody(Guid LineId, long Quantity);
    public sealed record ReceiptBody(
        List<ReceiptLineBody> Lines, DateOnly? Date = null, string? DeliveryNoteNumber = null);
    public sealed record ReasonBody(string? Reason = null);
    public sealed record InvoiceBody(string InvoiceNumber, long InvoicedTotal, decimal? Tolerance = null);
}
