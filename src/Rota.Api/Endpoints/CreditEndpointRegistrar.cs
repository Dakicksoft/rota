using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Credit;
using Rota.Domain.Credit;

namespace Rota.Api.Endpoints;

/// <summary>
/// Cari risk uçları. Limit belirleme ayrı bir izne bağlı: limiti yükselten kişi
/// tahsilat riskini üstlenmiş olur, listeyi görebilen herkesin kararı değildir.
/// </summary>
public sealed class CreditEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/credit").WithTags("credit").RequireAuthorization();

        group.MapGet("/watchlist", async (ISender sender, int limit = 50) =>
                TypedResults.Ok(await sender.Send(new GetCreditWatchlistQuery(limit))))
            .RequireAuthorization(Permissions.CreditListCredit)
            .Produces<IReadOnlyList<CustomerCreditDto>>()
            .WithSummary("Riskli cariler (en ağır karar üstte)");

        group.MapGet("/customers/{id:guid}", async (
                Guid id, ISender sender, long newOrderAmount = 0) =>
                await sender.Send(new GetCustomerCreditQuery(id, newOrderAmount)) is { } credit
                    ? Results.Ok(credit) : Results.NotFound())
            .RequireAuthorization(Permissions.CreditListCredit)
            .Produces<CustomerCreditDto>()
            .WithSummary("Müşterinin risk tablosu ve kararı");

        // Riskin hangi faturalardan geldiği. Yabancı para faturasında ekranda yalnızca
        // çevrilmiş tutar görünüyor; operatör rakamı doğrulayabilmeli.
        group.MapGet("/customers/{id:guid}/invoices", async (Guid id, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetCreditInvoicesQuery(id))))
            .RequireAuthorization(Permissions.CreditListCredit)
            .Produces<IReadOnlyList<CreditInvoiceDto>>()
            .WithSummary("Riske giren açık faturalar (kur ve TL karşılığıyla)");

        group.MapPut("/customers/{id:guid}", async (Guid id, TermsBody body, ISender sender) =>
                await sender.Send(new SetCustomerCreditTermsCommand(
                    id, body.CreditLimit, body.PaymentTermDays, body.BillingStatus, body.HoldReason))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.CreditManageCredit)
            .WithSummary("Kredi limiti, vade ve tahsilat durumunu belirle");
    }

    public sealed record TermsBody(
        long? CreditLimit, int? PaymentTermDays, BillingStatus BillingStatus, string? HoldReason);
}
