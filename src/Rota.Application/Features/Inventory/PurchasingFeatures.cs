using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Inventory;

namespace Rota.Application.Features.Inventory;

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

// ── Listeleme ────────────────────────────────────────────────────────────────
public sealed record GetPurchaseOrdersQuery(PurchaseOrderStatus? Status = null)
    : IRequest<IReadOnlyList<PurchaseOrderDto>>;

internal sealed class GetPurchaseOrdersHandler(IPurchasingService purchasing)
    : IRequestHandler<GetPurchaseOrdersQuery, IReadOnlyList<PurchaseOrderDto>>
{
    public async ValueTask<IReadOnlyList<PurchaseOrderDto>> Handle(
        GetPurchaseOrdersQuery request, CancellationToken cancellationToken)
    {
        var orders = await purchasing.ListAsync(request.Status, cancellationToken);

        return orders.Select(x => new PurchaseOrderDto(
            x.Order.Id, x.Order.Number, x.Order.VendorId, x.Order.VendorName,
            x.Order.WarehouseId, x.Order.OrderDate, x.Order.ExpectedOn,
            x.Order.Status.ToString(), PurchaseOrder.Label(x.Order.Status),
            x.Order.Subtotal, x.Order.TaxTotal, x.Order.Total, x.Order.Currency,
            x.Order.InvoiceNumber, x.Order.InvoicedTotal, x.Order.RejectionReason,
            x.Lines.Select(l => new PurchaseLineDto(
                l.Id, l.StockItemId, l.Description, l.OrderedQuantity, l.ReceivedQuantity,
                l.OutstandingQuantity, l.UnitPrice, l.TaxRate, l.LineTotal,
                l.IsFullyReceived)).ToList())).ToList();
    }
}

public sealed record GetReorderSuggestionsQuery : IRequest<IReadOnlyList<ReorderSuggestionDto>>;

internal sealed class GetReorderSuggestionsHandler(IPurchasingService purchasing)
    : IRequestHandler<GetReorderSuggestionsQuery, IReadOnlyList<ReorderSuggestionDto>>
{
    public async ValueTask<IReadOnlyList<ReorderSuggestionDto>> Handle(
        GetReorderSuggestionsQuery request, CancellationToken cancellationToken)
    {
        var suggestions = await purchasing.ReorderSuggestionsAsync(cancellationToken);

        return suggestions.Select(s => new ReorderSuggestionDto(
            s.VendorId, s.VendorName,
            s.Items.Select(GetInventoryHandler.Map).ToList())).ToList();
    }
}

// ── Komutlar ─────────────────────────────────────────────────────────────────
public sealed record CreatePurchaseOrderCommand(
    Guid VendorId, Guid WarehouseId, List<PurchaseLineInput> Lines,
    DateOnly? OrderDate = null, DateOnly? ExpectedOn = null, string? Notes = null)
    : IRequest<Guid>;

internal sealed class CreatePurchaseOrderHandler(IPurchasingService purchasing)
    : IRequestHandler<CreatePurchaseOrderCommand, Guid>
{
    public async ValueTask<Guid> Handle(
        CreatePurchaseOrderCommand request, CancellationToken cancellationToken)
    {
        var order = await purchasing.CreateAsync(
            request.VendorId, request.WarehouseId, request.Lines, request.OrderDate,
            request.ExpectedOn, request.Notes, cancellationToken);

        return order.Id;
    }
}

public sealed record PurchaseActionCommand(Guid OrderId, string Action, string? Reason = null)
    : IRequest<PurchaseResult>;

internal sealed class PurchaseActionHandler(IPurchasingService purchasing)
    : IRequestHandler<PurchaseActionCommand, PurchaseResult>
{
    public async ValueTask<PurchaseResult> Handle(
        PurchaseActionCommand request, CancellationToken cancellationToken) =>
        request.Action.ToLowerInvariant() switch
        {
            "submit" => await purchasing.SubmitAsync(request.OrderId, cancellationToken),
            "approve" => await purchasing.ApproveAsync(request.OrderId, cancellationToken),
            "cancel" => await purchasing.CancelAsync(
                request.OrderId, request.Reason ?? "", cancellationToken),
            _ => PurchaseResult.Fail($"Bilinmeyen işlem: {request.Action}"),
        };
}

public sealed record ReceivePurchaseCommand(
    Guid OrderId, List<ReceiptLineInput> Lines, DateOnly? Date = null,
    string? DeliveryNoteNumber = null) : IRequest<PurchaseResult>;

internal sealed class ReceivePurchaseHandler(IPurchasingService purchasing)
    : IRequestHandler<ReceivePurchaseCommand, PurchaseResult>
{
    public async ValueTask<PurchaseResult> Handle(
        ReceivePurchaseCommand request, CancellationToken cancellationToken) =>
        await purchasing.ReceiveAsync(
            request.OrderId, request.Lines, request.Date, request.DeliveryNoteNumber,
            cancellationToken);
}

public sealed record GoodsReceiptLineDto(
    Guid Id, Guid PurchaseOrderLineId, string Description, long Quantity, long UnitCost, long Value);

public sealed record GoodsReceiptDto(
    Guid Id, string PublicId, string Number, DateOnly ReceiptDate, string Status,
    string StatusLabel, string? DeliveryNoteNumber, long TotalValue,
    DateTime? ReversedAt, string? ReversalReason, bool CanReverse,
    IReadOnlyList<GoodsReceiptLineDto> Lines);

/// <summary>Siparişin mal kabul geçmişi — hangi kabulde ne girdiği tek tek okunur.</summary>
public sealed record GetGoodsReceiptsQuery(Guid OrderId) : IRequest<IReadOnlyList<GoodsReceiptDto>>;

internal sealed class GetGoodsReceiptsHandler(IPurchasingService purchasing)
    : IRequestHandler<GetGoodsReceiptsQuery, IReadOnlyList<GoodsReceiptDto>>
{
    public async ValueTask<IReadOnlyList<GoodsReceiptDto>> Handle(
        GetGoodsReceiptsQuery request, CancellationToken cancellationToken) =>
        (await purchasing.ReceiptsAsync(request.OrderId, cancellationToken))
        .Select(r => new GoodsReceiptDto(
            r.Receipt.Id, r.Receipt.PublicId, r.Receipt.Number, r.Receipt.ReceiptDate,
            r.Receipt.Status.ToString(), GoodsReceipt.Label(r.Receipt.Status),
            r.Receipt.DeliveryNoteNumber, r.Receipt.TotalValue,
            r.Receipt.ReversedAt, r.Receipt.ReversalReason, r.Receipt.CanReverse,
            r.Lines.Select(l => new GoodsReceiptLineDto(
                l.Id, l.PurchaseOrderLineId, l.Description, l.Quantity, l.UnitCost, l.Value)).ToList()))
        .ToList();
}

public sealed record ReverseGoodsReceiptCommand(Guid ReceiptId, string Reason)
    : IRequest<PurchaseResult>;

internal sealed class ReverseGoodsReceiptHandler(IPurchasingService purchasing)
    : IRequestHandler<ReverseGoodsReceiptCommand, PurchaseResult>
{
    public async ValueTask<PurchaseResult> Handle(
        ReverseGoodsReceiptCommand request, CancellationToken cancellationToken) =>
        await purchasing.ReverseReceiptAsync(request.ReceiptId, request.Reason, cancellationToken);
}

public sealed record MatchInvoiceQuery(Guid OrderId, long InvoicedTotal, decimal? Tolerance = null)
    : IRequest<MatchDto?>;

internal sealed class MatchInvoiceHandler(IPurchasingService purchasing)
    : IRequestHandler<MatchInvoiceQuery, MatchDto?>
{
    public async ValueTask<MatchDto?> Handle(
        MatchInvoiceQuery request, CancellationToken cancellationToken)
    {
        var match = await purchasing.MatchAsync(
            request.OrderId, request.InvoicedTotal, request.Tolerance, cancellationToken);

        return match is null ? null : new MatchDto(
            match.Outcome.ToString(), PurchaseOrder.Label(match.Outcome), match.CanPay,
            match.OrderedTotal, match.ReceivedTotal, match.InvoicedTotal, match.Difference,
            match.Findings.ToList());
    }
}

public sealed record AttachInvoiceCommand(
    Guid OrderId, string InvoiceNumber, long InvoicedTotal, decimal? Tolerance = null)
    : IRequest<PurchaseResult>;

internal sealed class AttachInvoiceHandler(IPurchasingService purchasing)
    : IRequestHandler<AttachInvoiceCommand, PurchaseResult>
{
    public async ValueTask<PurchaseResult> Handle(
        AttachInvoiceCommand request, CancellationToken cancellationToken) =>
        await purchasing.AttachInvoiceAsync(
            request.OrderId, request.InvoiceNumber, request.InvoicedTotal,
            request.Tolerance, cancellationToken);
}
