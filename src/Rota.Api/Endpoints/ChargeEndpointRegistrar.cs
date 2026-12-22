using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Charges;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Ek hizmet ücretleri ve yakıt farkı uçları.
///
/// <para>Tarifeler şirket genelinde tanımlanır; sipariş ücretleri sipariş bağlamında yaşar.
/// İkisi ayrı grup: tarifeyi muhasebe/yönetim kurar, ücreti sevkiyatçı sahada ekler.</para>
/// </summary>
public sealed class ChargeEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        // ── Ek hizmet tarifeleri ────────────────────────────────────────────────
        var tariffs = routes.MapGroup("/int/v1/accessorial-tariffs")
            .WithTags("accessorial-tariffs").RequireAuthorization();

        tariffs.MapGet("/", async (ISender sender, bool activeOnly = false) =>
                TypedResults.Ok(await sender.Send(new GetAccessorialTariffsQuery(activeOnly))))
            .RequireAuthorization(Permissions.ChargesListTariff)
            .Produces<IReadOnlyList<AccessorialTariffDto>>()
            .WithSummary("Ek hizmet tarifelerini listele");

        tariffs.MapPost("/", async (CreateAccessorialTariffCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.ChargesManageTariff)
            .WithSummary("Ek hizmet tarifesi tanımla");

        tariffs.MapPut("/{id:guid}", async (Guid id, UpdateTariffBody body, ISender sender) =>
                await sender.Send(new UpdateAccessorialTariffCommand(
                    id, body.UnitPrice, body.Unit, body.Name, body.FreeUnits,
                    body.MinimumCharge, body.MaximumCharge, body.Notes))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.ChargesManageTariff)
            .WithSummary("Tarifeyi güncelle");

        tariffs.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteAccessorialTariffCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.ChargesManageTariff)
            .WithSummary("Tarifeyi sil");

        // ── Sipariş ücretleri ───────────────────────────────────────────────────
        var charges = routes.MapGroup("/int/v1/orders/{orderId:guid}/charges")
            .WithTags("order-charges").RequireAuthorization();

        charges.MapGet("/", async (Guid orderId, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetOrderChargesQuery(orderId))))
            .RequireAuthorization(Permissions.ChargesListCharge)
            .Produces<IReadOnlyList<OrderChargeDto>>()
            .WithSummary("Siparişin ek ücret kalemleri");

        charges.MapPost("/", async (Guid orderId, AddChargeBody body, ISender sender) =>
                await sender.Send(new AddOrderChargeCommand(
                    orderId, body.Type, body.Quantity, body.UnitPrice, body.Description,
                    body.Party, body.WaypointId, body.Notes)) is { } id
                    ? Results.Ok(new { id })
                    : Results.NotFound())
            .RequireAuthorization(Permissions.ChargesManageCharge)
            .WithSummary("Siparişe ek ücret ekle");

        charges.MapPost("/recalculate-detention", async (Guid orderId, ISender sender) =>
                TypedResults.Ok(await sender.Send(new RecalculateDetentionCommand(orderId))))
            .RequireAuthorization(Permissions.ChargesManageCharge)
            .Produces<ChargeCalculationResult>()
            .WithSummary("Fiili bekleme sürelerinden ücret hesapla");

        // Tek kalem işlemleri sipariş bağlamı gerektirmiyor — ayrı grup.
        var charge = routes.MapGroup("/int/v1/order-charges")
            .WithTags("order-charges").RequireAuthorization();

        charge.MapPut("/{id:guid}/billable", async (Guid id, bool isBillable, ISender sender) =>
            {
                try
                {
                    return await sender.Send(new SetChargeBillableCommand(id, isBillable))
                        ? Results.NoContent() : Results.NotFound();
                }
                catch (InvalidOperationException ex)
                {
                    return Results.UnprocessableEntity(new { error = ex.Message });
                }
            })
            .RequireAuthorization(Permissions.ChargesManageCharge)
            .WithSummary("Kalemi faturaya dâhil et / çıkar");

        charge.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
            {
                try
                {
                    return await sender.Send(new DeleteOrderChargeCommand(id))
                        ? Results.NoContent() : Results.NotFound();
                }
                catch (InvalidOperationException ex)
                {
                    return Results.UnprocessableEntity(new { error = ex.Message });
                }
            })
            .RequireAuthorization(Permissions.ChargesManageCharge)
            .WithSummary("Ücret kalemini sil");

        // ── Yakıt farkı ─────────────────────────────────────────────────────────
        var fuel = routes.MapGroup("/int/v1/fuel-surcharges")
            .WithTags("fuel-surcharges").RequireAuthorization();

        fuel.MapGet("/", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetFuelSurchargesQuery())))
            .RequireAuthorization(Permissions.ChargesListTariff)
            .Produces<IReadOnlyList<FuelSurchargeScheduleDto>>()
            .WithSummary("Yakıt farkı tarifelerini listele");

        fuel.MapPost("/", async (CreateFuelSurchargeCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.ChargesManageTariff)
            .WithSummary("Yakıt farkı tarifesi ve kademeleri tanımla");

        fuel.MapPut("/{id:guid}/diesel-price", async (Guid id, long price, ISender sender) =>
                await sender.Send(new UpdateDieselPriceCommand(id, price))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.ChargesManageTariff)
            .WithSummary("Güncel motorin fiyatını güncelle (kuruş/litre)");

        fuel.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteFuelSurchargeCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.ChargesManageTariff)
            .WithSummary("Yakıt farkı tarifesini sil");
    }

    public sealed record UpdateTariffBody(
        long UnitPrice, string? Unit, string? Name, decimal FreeUnits,
        long? MinimumCharge, long? MaximumCharge, string? Notes);

    public sealed record AddChargeBody(
        AccessorialType Type, decimal Quantity, long? UnitPrice, string? Description,
        ChargeParty Party, Guid? WaypointId, string? Notes);
}
