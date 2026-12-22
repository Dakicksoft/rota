using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Kurumsal fiyat teklifi uçları — durum makinesi, revizyon ve kazanma oranı.
/// </summary>
public sealed class QuotationEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/quotations").WithTags("quotations").RequireAuthorization();

        group.MapGet("/", async (
                IQuotationService service, CancellationToken ct,
                QuotationStatus? status = null, Guid? customerId = null) =>
                TypedResults.Ok((await service.ListAsync(status, customerId, ct)).Select(Map).ToList()))
            .RequireAuthorization(Permissions.LedgerListInvoice)
            .Produces<List<QuotationDto>>()
            .WithSummary("Teklifleri listele");

        group.MapGet("/stats", async (
                IQuotationService service, CancellationToken ct,
                DateOnly? from = null, DateOnly? to = null) =>
                TypedResults.Ok(await service.StatsAsync(from, to, ct)))
            .RequireAuthorization(Permissions.LedgerListInvoice)
            .Produces<QuotationStats>()
            .WithSummary("Kazanma oranı ve kayıp nedenleri");

        group.MapGet("/{id:guid}", async (Guid id, IQuotationService service, CancellationToken ct) =>
            {
                var (quotation, lines) = await service.GetAsync(id, ct);

                return quotation is null
                    ? Results.NotFound()
                    : Results.Ok(new
                    {
                        Quotation = Map(quotation),
                        Lines = lines.Select(l => new LineDto(
                            l.Id, l.Description, l.OriginCity, l.DestinationCity,
                            l.Quantity, l.Unit, l.UnitPrice, l.TaxRate, l.LineTotal, l.TaxAmount)),
                    });
            })
            .RequireAuthorization(Permissions.LedgerViewInvoice)
            .WithSummary("Teklif detayı (satırlarla)");

        group.MapPost("/", async (QuotationBody body, IQuotationService service, CancellationToken ct) =>
            {
                var quotation = await service.CreateAsync(
                    body.CustomerId, body.Title, ToInputs(body.Lines), body.ValidUntil,
                    body.FreightTariffId, body.Terms, body.Notes, ct);

                return Results.Ok(new { id = quotation.Id, number = quotation.Number });
            })
            .RequireAuthorization(Permissions.LedgerCreateInvoice)
            .WithSummary("Teklif oluştur");

        group.MapPost("/{id:guid}/send", async (Guid id, IQuotationService service, CancellationToken ct) =>
                Respond(await service.SendAsync(id, ct)))
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Teklifi müşteriye gönder");

        group.MapPost("/{id:guid}/accept", async (Guid id, IQuotationService service, CancellationToken ct) =>
                Respond(await service.AcceptAsync(id, ct)))
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Teklif kabul edildi");

        group.MapPost("/{id:guid}/reject", async (
                Guid id, RejectBody body, IQuotationService service, CancellationToken ct) =>
                Respond(await service.RejectAsync(id, body.Reason, body.Note, ct)))
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Teklif reddedildi — kayıp nedeni zorunlu");

        group.MapPost("/{id:guid}/withdraw", async (
                Guid id, ReasonBody? body, IQuotationService service, CancellationToken ct) =>
                Respond(await service.WithdrawAsync(id, body?.Reason, ct)))
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Teklifi geri çek");

        group.MapPost("/{id:guid}/revise", async (
                Guid id, ReviseBody body, IQuotationService service, CancellationToken ct) =>
            {
                var result = await service.ReviseAsync(id, ToInputs(body.Lines), body.ValidUntil, ct);

                return result.Success
                    ? Results.Ok(new { id = result.QuotationId })
                    : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Yeni sürüm çıkar — eski sürüm saklanır");
    }

    private static IResult Respond(QuotationResult result) =>
        result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });

    private static List<QuotationLineInput> ToInputs(List<LineBody> lines) =>
        lines.Select(l => new QuotationLineInput(
            l.Description, l.Quantity, l.UnitPrice, l.TaxRate,
            l.OriginCity, l.DestinationCity, l.Unit)).ToList();

    private static QuotationDto Map(Quotation q) => new(
        q.Id, q.Number, q.Revision, q.CustomerId, q.CustomerName, q.Title,
        q.Status.ToString(), Quotation.Label(q.Status), q.IssueDate, q.ValidUntil,
        q.Subtotal, q.TaxTotal, q.Total, q.Currency,
        q.LossReason.ToString(), Quotation.Label(q.LossReason), q.LossNote,
        q.SentAt, q.RespondedAt, q.IsEditable);

    public sealed record QuotationDto(
        Guid Id, string Number, int Revision, Guid CustomerId, string CustomerName, string Title,
        string Status, string StatusLabel, DateOnly IssueDate, DateOnly ValidUntil,
        long Subtotal, long TaxTotal, long Total, string Currency,
        string LossReason, string LossReasonLabel, string? LossNote,
        DateTime? SentAt, DateTime? RespondedAt, bool IsEditable);

    public sealed record LineDto(
        Guid Id, string Description, string? OriginCity, string? DestinationCity,
        long Quantity, string? Unit, long UnitPrice, decimal TaxRate, long LineTotal, long TaxAmount);

    public sealed record LineBody(
        string Description, long Quantity, long UnitPrice, decimal TaxRate = VatRates.Standard,
        string? OriginCity = null, string? DestinationCity = null, string? Unit = null);

    public sealed record QuotationBody(
        Guid CustomerId, string Title, List<LineBody> Lines, DateOnly? ValidUntil = null,
        Guid? FreightTariffId = null, string? Terms = null, string? Notes = null);

    public sealed record ReviseBody(List<LineBody> Lines, DateOnly? ValidUntil = null);

    public sealed record RejectBody(QuotationLossReason Reason, string? Note = null);

    public sealed record ReasonBody(string? Reason = null);
}
