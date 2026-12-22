using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Orchestration.OptimizeOrders;

namespace Rota.Api.Endpoints;

/// <summary>Orkestrasyon uçları (konsol) — sipariş optimizasyonu ve sefer planı üretimi.</summary>
public sealed class OrchestratorEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/orchestrator").WithTags("orchestrator").RequireAuthorization();

        group.MapPost("/optimize", async (OptimizeOrdersCommand command, ISender sender) =>
                TypedResults.Ok(await sender.Send(command)))
            .RequireAuthorization(Permissions.FleetOpsOptimizeOrder)
            .Produces<OptimizeOrdersResult>()
            .WithSummary("Siparişleri optimize et (+ opsiyonel sefer planı oluştur & ata)")
            .WithDescription("Gövde: { orderIds, driverIds, assignAndCommit }. Sürücü/sipariş konumlarına göre atar.");
    }
}
