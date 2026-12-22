using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.OrderConfigs;
using Rota.Application.Features.OrderConfigs.CreateOrderConfig;
using Rota.Application.Features.OrderConfigs.GetOrderConfigs;

namespace Rota.Api.Endpoints;

/// <summary>Sipariş yapılandırması uçları (konsol) — sipariş tipleri + durum akışı tanımları.</summary>
public sealed class OrderConfigsEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/order-configs").WithTags("order-configs").RequireAuthorization();

        group.MapGet("/", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetOrderConfigsQuery())))
            .RequireAuthorization(Permissions.FleetOpsListOrderConfig)
            .Produces<IReadOnlyList<OrderConfigDto>>()
            .WithSummary("Sipariş yapılandırmalarını listele");

        group.MapPost("/", async (CreateOrderConfigCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.FleetOpsManageOrderConfig)
            .WithSummary("Sipariş yapılandırması oluştur");
    }
}
