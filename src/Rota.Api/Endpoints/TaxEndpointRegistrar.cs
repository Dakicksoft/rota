using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// KDV mahsuplaştırması ve şüpheli alacak uçları. İkisi de yevmiye yazdığı için
/// yönetim yetkisi ister; önizleme ve listeleme okuma yetkisiyle çalışır.
/// </summary>
public sealed class TaxEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var vat = routes.MapGroup("/int/v1/ledger/vat").WithTags("vat").RequireAuthorization();

        vat.MapGet("/{year:int}/{month:int}", async (
                int year, int month, IVatSettlementService service, CancellationToken ct) =>
                TypedResults.Ok(await service.SettleAsync(year, month, post: false, ct)))
            .RequireAuthorization(Permissions.LedgerListAccount)
            .Produces<VatSettlementResult>()
            .WithSummary("KDV mahsup önizlemesi — kayıt yazmaz");

        vat.MapPost("/{year:int}/{month:int}", async (
                int year, int month, IVatSettlementService service, CancellationToken ct) =>
            {
                var result = await service.SettleAsync(year, month, post: true, ct);
                return result.Success ? Results.Ok(result) : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .Produces<VatSettlementResult>()
            .WithSummary("Dönemin KDV mahsubunu yaz (391/191 → 360 veya 190)");

        var doubtful = routes.MapGroup("/int/v1/ledger/doubtful")
            .WithTags("doubtful").RequireAuthorization();

        doubtful.MapGet("/", async (IDoubtfulReceivableService service, CancellationToken ct) =>
                TypedResults.Ok((await service.ListAsync(ct)).Select(Map).ToList()))
            .RequireAuthorization(Permissions.LedgerListInvoice)
            .Produces<List<DoubtfulDto>>()
            .WithSummary("Şüpheli alacaklar");

        doubtful.MapPost("/{invoiceId:guid}", async (
                Guid invoiceId, MarkBody body, IDoubtfulReceivableService service, CancellationToken ct) =>
            {
                var result = await service.MarkAsync(invoiceId, body.Reason, body.ProvisionAmount, ct);
                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Alacağı şüpheli hâle getir ve karşılık ayır (128 / 120, 654 / 129)");

        doubtful.MapPost("/{invoiceId:guid}/recover", async (
                Guid invoiceId, RecoverBody body, IDoubtfulReceivableService service, CancellationToken ct) =>
            {
                var result = await service.RecoverAsync(
                    invoiceId, body.Amount, body.CashAccountCode ?? ChartOfAccounts.Bank, ct);

                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Şüpheli alacağı tahsil et; karşılık çözülür (129 / 644)");

        doubtful.MapPost("/{invoiceId:guid}/write-off", async (
                Guid invoiceId, IDoubtfulReceivableService service, CancellationToken ct) =>
            {
                var result = await service.WriteOffAsync(invoiceId, ct);
                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Alacağı kayıttan düş (129 / 128)");
    }

    private static DoubtfulDto Map(LedgerInvoice i) => new(
        i.Id, i.Number, i.IssueDate, i.DueDate, i.Total, i.Balance,
        i.ProvisionAmount, i.DoubtfulAt, i.DoubtfulReason, i.WrittenOffAt, i.IsDoubtful);

    public sealed record DoubtfulDto(
        Guid Id, string Number, DateOnly IssueDate, DateOnly? DueDate, long Total, long Balance,
        long ProvisionAmount, DateTime? DoubtfulAt, string? Reason, DateTime? WrittenOffAt,
        bool IsDoubtful);

    public sealed record MarkBody(string Reason, long? ProvisionAmount = null);

    public sealed record RecoverBody(long Amount, string? CashAccountCode = null);
}
