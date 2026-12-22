using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Delays;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Randevu ve gecikme uçları. Gecikme kaydı ceza müzakeresinin dayanağı olduğu için
/// sorumluluk atama ayrı bir izne bağlı — sahadaki herkes kusur yazamamalı.
/// </summary>
public sealed class DelayEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/delays").WithTags("delays").RequireAuthorization();

        group.MapGet("/open", async (ISender sender, int limit = 50) =>
                TypedResults.Ok(await sender.Send(new GetOpenDelaysQuery(limit))))
            .RequireAuthorization(Permissions.DelaysListDelay)
            .Produces<IReadOnlyList<WaypointDelayDto>>()
            .WithSummary("Sorumluluğu belirlenmemiş gecikmeler");

        group.MapGet("/statistics", async (ISender sender, DateTime from, DateTime to, Guid? vendorId = null) =>
                TypedResults.Ok(await sender.Send(new GetDelayStatisticsQuery(from, to, vendorId))))
            .RequireAuthorization(Permissions.DelaysListDelay)
            .Produces<DelayStatistics>()
            .WithSummary("Randevu performansı (zamanında varış oranı, kusur dağılımı)");

        group.MapPut("/{id:guid}/fault", async (Guid id, AssignFaultBody body, ISender sender) =>
                await sender.Send(new AssignDelayFaultCommand(id, body.FaultParty, body.Reason, body.Description))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.DelaysAssignFault)
            .WithSummary("Gecikmeye sorumluluk ve sebep ata");

        group.MapPut("/{id:guid}/disputed", async (Guid id, bool disputed, ISender sender) =>
                await sender.Send(new SetDelayDisputedCommand(id, disputed))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.DelaysAssignFault)
            .WithSummary("İtiraz edildi olarak işaretle");

        // ── Sipariş bağlamı ─────────────────────────────────────────────────────
        var orders = routes.MapGroup("/int/v1/orders/{orderId:guid}/delays")
            .WithTags("delays").RequireAuthorization();

        orders.MapGet("/", async (Guid orderId, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetOrderDelaysQuery(orderId))))
            .RequireAuthorization(Permissions.DelaysListDelay)
            .Produces<IReadOnlyList<WaypointDelayDto>>()
            .WithSummary("Siparişin gecikmeleri");

        orders.MapPost("/evaluate", async (Guid orderId, ISender sender) =>
                TypedResults.Ok(await sender.Send(new EvaluateOrderDelaysCommand(orderId))))
            .RequireAuthorization(Permissions.DelaysManageDelay)
            .Produces<DelayEvaluationResult>()
            .WithSummary("Fiili varışları randevuyla karşılaştır, gecikmeleri güncelle");

        // ── Durak (randevu ve zaman damgası) ────────────────────────────────────
        var waypoints = routes.MapGroup("/int/v1/waypoints")
            .WithTags("waypoints").RequireAuthorization();

        waypoints.MapPut("/{id:guid}/appointment", async (Guid id, AppointmentBody body, ISender sender) =>
                await sender.Send(new SetWaypointAppointmentCommand(
                    id, body.Type, body.From, body.To, body.FlexMinutes, body.DockCode, body.Reference))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.DelaysManageDelay)
            .WithSummary("Durağın randevusunu belirle");

        waypoints.MapPost("/{id:guid}/arrived", async (Guid id, ISender sender, DateTime? at = null) =>
                await sender.Send(new MarkWaypointTimeCommand(id, Departed: false, at))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.DelaysManageDelay)
            .WithSummary("Durağa varışı damgala");

        waypoints.MapPost("/{id:guid}/departed", async (Guid id, ISender sender, DateTime? at = null) =>
                await sender.Send(new MarkWaypointTimeCommand(id, Departed: true, at))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.DelaysManageDelay)
            .WithSummary("Duraktan ayrılışı damgala");
    }

    public sealed record AssignFaultBody(
        DelayFaultParty? FaultParty, DelayReason? Reason, string? Description);

    public sealed record AppointmentBody(
        AppointmentType Type, DateTime? From, DateTime? To,
        int FlexMinutes, string? DockCode, string? Reference);
}
