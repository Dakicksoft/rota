using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Analytics.GetOverview;
using Rota.Application.Features.Analytics.GetSetupStatus;

namespace Rota.Api.Endpoints;

/// <summary>Analitik/dashboard uçları (konsol).</summary>
public sealed class AnalyticsEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/analytics").WithTags("analytics").RequireAuthorization();

        group.MapGet("/overview", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetAnalyticsOverviewQuery())))
            .RequireAuthorization(Permissions.FleetOpsViewAnalytics)
            .Produces<AnalyticsOverviewDto>()
            .WithSummary("Operasyon özet metrikleri")
            .WithDescription("Sipariş durum dağılımı, aktif sipariş, sürücü/araç sayıları.");

        // Kurulum durumu ayrı bir uçta: özet metrikler her panel açılışında,
        // kurulum durumu ise yalnızca kurulum bitene kadar sorulacak bir bilgi.
        // Aynı DTO'ya sıkıştırmak, kurulumu bitmiş şirketlere de her seferinde
        // beş fazladan sorgu ödettirirdi.
        group.MapGet("/setup-status", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetSetupStatusQuery())))
            .RequireAuthorization(Permissions.FleetOpsViewAnalytics)
            .Produces<SetupStatusDto>()
            .WithSummary("İlk kurulum adımlarının durumu")
            .WithDescription("Araç, sürücü, adres, tarife ve ilk sipariş adımlarından hangileri tamamlandı.");
    }
}
