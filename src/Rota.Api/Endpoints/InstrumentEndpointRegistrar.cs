using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Ledger.Instruments;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Çek/senet portföyü uçları. Her durum değişikliği muhasebe kaydı doğurduğu için
/// tahsilat yetkisiyle korunur.
/// </summary>
public sealed class InstrumentEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/instruments")
            .WithTags("instruments").RequireAuthorization();

        group.MapGet("/", async (
                ISender sender, InstrumentDirection? direction = null, InstrumentStatus? status = null,
                Guid? partyId = null, bool openOnly = false, int page = 1, int pageSize = 25) =>
                TypedResults.Ok(await sender.Send(new GetInstrumentsQuery(
                    direction, status, partyId, openOnly, page, pageSize))))
            .RequireAuthorization(Permissions.LedgerListInvoice)
            .Produces<PaginatedResult<InstrumentDto>>()
            .WithSummary("Çek/senet listesi (vadesi yaklaşan üstte)");

        group.MapGet("/portfolio", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetInstrumentPortfolioQuery())))
            .RequireAuthorization(Permissions.LedgerListInvoice)
            .Produces<InstrumentPortfolioDto>()
            .WithSummary("Portföy özeti ve vade dilimleri");

        group.MapPost("/", async (RegisterBody body, ISender sender) =>
                await sender.Send(new RegisterInstrumentCommand(
                    body.Kind, body.Direction, body.SerialNumber, body.Amount,
                    body.IssueDate, body.DueDate, body.DrawerName, body.PartyId, body.PartyType,
                    body.BankName, body.BankBranch, body.DrawerTaxNumber, body.Currency,
                    body.Notes)) is { } id
                    ? Results.Ok(new { id })
                    : Results.BadRequest(new { error = "Evrak kaydedilemedi." }))
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("Çek/senet kaydet (muhasebe kaydı birlikte atılır)");

        group.MapPost("/{id:guid}/{action}", async (
                Guid id, string action, ActionBody? body, ISender sender) =>
            {
                var result = await sender.Send(new InstrumentActionCommand(
                    id, action, body?.Bank, body?.Reason, body?.VendorId, body?.CashAccountCode));

                return result.Success
                    ? Results.NoContent()
                    : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageInvoice)
            .WithSummary("İşlem: collection | collect | bounce | endorse | return | pay");
    }

    public sealed record RegisterBody(
        InstrumentKind Kind, InstrumentDirection Direction, string SerialNumber, long Amount,
        DateOnly IssueDate, DateOnly DueDate, string DrawerName,
        Guid? PartyId, string? PartyType, string? BankName, string? BankBranch,
        string? DrawerTaxNumber, string? Currency, string? Notes);

    public sealed record ActionBody(
        string? Bank, string? Reason, Guid? VendorId, string? CashAccountCode);
}
