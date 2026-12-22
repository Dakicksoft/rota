using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Ledger.Fx;

namespace Rota.Api.Endpoints;

/// <summary>
/// Döviz kuru ve kur farkı uçları. Değerleme muhasebe kaydı doğurduğu için yazma
/// yetkisiyle korunur; kur tablosunu okumak listeleme yetkisi ister.
/// </summary>
public sealed class FxEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/fx").WithTags("fx").RequireAuthorization();

        group.MapGet("/rates", async (
                ISender sender, DateOnly? from = null, DateOnly? to = null, string? currency = null) =>
                TypedResults.Ok(await sender.Send(new GetExchangeRatesQuery(from, to, currency))))
            .RequireAuthorization(Permissions.LedgerListAccount)
            .Produces<IReadOnlyList<ExchangeRateDto>>()
            .WithSummary("Kur tablosu (varsayılan son 30 gün)");

        group.MapPost("/rates/sync", async (ISender sender, DateOnly? date = null) =>
            {
                var result = await sender.Send(new SyncExchangeRatesCommand(date));
                return result.Success ? Results.Ok(result) : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .Produces<RateSyncResult>()
            .WithSummary("TCMB günlük bültenini çek");

        group.MapPost("/rates", async (RateBody body, ISender sender) =>
                TypedResults.Ok(await sender.Send(new UpsertExchangeRateCommand(
                    body.Currency, body.Date, body.ForexBuying, body.ForexSelling,
                    body.BanknoteBuying, body.BanknoteSelling, body.Unit))))
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .Produces<ExchangeRateDto>()
            .WithSummary("Kuru elle gir veya güncelle");

        group.MapGet("/revaluation", async (ISender sender, DateOnly? asOf = null) =>
                TypedResults.Ok(await sender.Send(new RevalueCommand(asOf))))
            .RequireAuthorization(Permissions.LedgerListAccount)
            .Produces<RevaluationDto>()
            .WithSummary("Dönem sonu değerleme önizlemesi — kayıt yazmaz");

        group.MapPost("/revaluation", async (ISender sender, DateOnly? asOf = null) =>
                TypedResults.Ok(await sender.Send(new RevalueCommand(asOf, Post: true))))
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .Produces<RevaluationDto>()
            .WithSummary("Dönem sonu değerlemeyi muhasebeleştir (646/656)");
    }

    public sealed record RateBody(
        string Currency, DateOnly Date, decimal ForexBuying, decimal? ForexSelling = null,
        decimal? BanknoteBuying = null, decimal? BanknoteSelling = null, int Unit = 1);
}
