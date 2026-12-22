using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Ledger.Periods;

namespace Rota.Api.Endpoints;

/// <summary>
/// Muhasebe dönemi ve yıl sonu kapanış uçları. Kapatma, kilitleme ve kapanış defterin
/// geçmişini dondurduğu için yazma yetkisi ister; yıl tablosu okuma yetkisiyle görülür.
/// </summary>
public sealed class AccountingPeriodEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/periods").WithTags("periods").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int? year = null) =>
                TypedResults.Ok(await sender.Send(new GetAccountingPeriodsQuery(year))))
            .RequireAuthorization(Permissions.LedgerListAccount)
            .Produces<PeriodYearDto>()
            .WithSummary("Yılın dönem tablosu ve kapanış durumu");

        group.MapPost("/close", async (CloseBody body, ISender sender) =>
            {
                var result = await sender.Send(new CloseAccountingPeriodCommand(
                    body.Year, body.Month, body.HardLock, body.Notes));

                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .WithSummary("Dönemi kapat ya da kilitle");

        group.MapPost("/reopen", async (ReopenBody body, ISender sender) =>
            {
                var result = await sender.Send(new ReopenAccountingPeriodCommand(
                    body.Year, body.Month, body.Reason));

                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .WithSummary("Kapalı dönemi gerekçesiyle yeniden aç");

        group.MapGet("/{year:int}/year-end", async (int year, ISender sender, long taxProvision = 0) =>
                TypedResults.Ok(await sender.Send(new RunYearEndCloseCommand(year, taxProvision))))
            .RequireAuthorization(Permissions.LedgerListAccount)
            .Produces<YearEndCloseResult>()
            .WithSummary("Yıl sonu kapanış önizlemesi — kayıt yazmaz");

        group.MapPost("/{year:int}/year-end", async (int year, YearEndBody body, ISender sender) =>
            {
                var result = await sender.Send(new RunYearEndCloseCommand(year, body.TaxProvision, Post: true));
                return result.Success ? Results.Ok(result) : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .Produces<YearEndCloseResult>()
            .WithSummary("Yıl sonu kapanışını yaz ve yılı kilitle");

        group.MapPost("/{year:int}/transfer", async (int year, ISender sender) =>
            {
                var result = await sender.Send(new TransferRetainedEarningsCommand(year));
                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .WithSummary("Dönem sonucunu geçmiş yıllara devret");
    }

    public sealed record CloseBody(int Year, int Month, bool HardLock = false, string? Notes = null);

    public sealed record ReopenBody(int Year, int Month, string Reason);

    public sealed record YearEndBody(long TaxProvision = 0);
}
