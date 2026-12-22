using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Orders;
using Rota.Application.Features.Orders.CreateOrder;
using Rota.Application.Features.Orders.GetOrder;
using Rota.Application.Features.Orders.GetOrders;
using Rota.Application.Features.Orders.Lifecycle;
using Rota.Application.Features.Orders.UpdateActivity;

namespace Rota.Api.Endpoints;

/// <summary>
/// Sipariş uçları (konsol) — Fleet-Ops'un kalbi. Oluşturma tek çağrıda yük+koli+durak+takip zincirini
/// kurar; yaşam döngüsü (durum/atama/iptal) takip geçmişine yansır. Tam dispatch/Flow motoru Faz 2d.
/// </summary>
public sealed class OrdersEndpointRegistrar : IEndpointRegistrar
{
    public sealed record UpdateStatusRequest(string Status, string? Code, string? Details);
    public sealed record AssignRequest(Guid? DriverId, Guid? VehicleId);
    public sealed record ActivityRequest(string ActivityCode, ProofInput? Proof, double? Longitude, double? Latitude);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/orders").WithTags("orders").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, string? status = null) =>
                TypedResults.Ok(await sender.Send(new GetOrdersQuery(page, pageSize, status))))
            .RequireAuthorization(Permissions.FleetOpsListOrder)
            .Produces<PaginatedResult<OrderDto>>()
            .WithSummary("Siparişleri listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetOrderQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewOrder)
            .Produces<OrderDetailDto>()
            .WithSummary("Sipariş detayı (yük + koliler + duraklar + takip)");

        group.MapPost("/", async (CreateOrderCommand command, ISender sender) =>
                TypedResults.Ok(await sender.Send(command)))
            .RequireAuthorization(Permissions.FleetOpsCreateOrder)
            .Produces<CreateOrderResult>()
            .WithSummary("Sipariş oluştur")
            .WithDescription("Yük + koliler + duraklar + takip numarası + sipariş + ilk takip durumunu tek işlemde kurar.");

        group.MapPatch("/{id:guid}/status", async (Guid id, UpdateStatusRequest body, ISender sender) =>
                await sender.Send(new UpdateOrderStatusCommand(id, body.Status, body.Code, body.Details))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateOrder)
            .WithSummary("Sipariş durumunu güncelle (+ takip satırı)");

        group.MapPost("/{id:guid}/assign", async (Guid id, AssignRequest body, ISender sender) =>
                await sender.Send(new AssignOrderCommand(id, body.DriverId, body.VehicleId))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsAssignOrder)
            .WithSummary("Siparişe sürücü/araç ata");

        group.MapPost("/{id:guid}/activity", async (Guid id, ActivityRequest body, ISender sender) =>
            {
                var result = await sender.Send(
                    new UpdateOrderActivityCommand(id, body.ActivityCode, body.Proof, body.Longitude, body.Latitude));
                return result is null ? Results.NotFound()
                    : result.Success ? Results.Ok(result)
                    : Results.UnprocessableEntity(result);
            })
            .RequireAuthorization(Permissions.FleetOpsDispatchOrder)
            .Produces<UpdateActivityResult>()
            .WithSummary("Sipariş aktivitesini ilerlet (akış-doğrulamalı) + POD")
            .WithDescription("OrderConfig.Flow'a göre bir sonraki aktiviteye geçer; geçersiz geçiş 422 döner.");

        group.MapPost("/{id:guid}/cancel", async (Guid id, ISender sender) =>
                await sender.Send(new CancelOrderCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsCancelOrder)
            .WithSummary("Sipariş iptal et");
    }
}
