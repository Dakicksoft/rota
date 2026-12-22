using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Orders.Scanning;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Barkod okutma uçları. Okutma sürücünün işi olduğu için ayrı izin ailesi kullanılır —
/// sürücünün sipariş güncelleme yetkisi yoktur ama koli okutabilmelidir.
/// </summary>
public sealed class ParcelScanEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/orders/{orderId:guid}/scans")
            .WithTags("scans").RequireAuthorization();

        group.MapPost("/", async (Guid orderId, ScanBody body, ISender sender) =>
                await sender.Send(new ScanParcelCommand(
                    orderId, body.Barcode, body.ScanType, body.WaypointId,
                    body.Latitude, body.Longitude)) is { } result
                    ? Results.Ok(result) : Results.NotFound())
            .RequireAuthorization(Permissions.ScansRecordScan)
            .Produces<ScanResultDto>()
            .WithSummary("Koli barkodu okut (başarısız okutma da kaydedilir)");

        group.MapGet("/", async (Guid orderId, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetParcelScansQuery(orderId))))
            .RequireAuthorization(Permissions.ScansListScan)
            .Produces<IReadOnlyList<ParcelScanDto>>()
            .WithSummary("Siparişin okutma geçmişi");

        group.MapGet("/reconciliation", async (
                Guid orderId, ISender sender, Guid? waypointId = null,
                ParcelScanType scanType = ParcelScanType.Delivery) =>
                await sender.Send(new GetScanReconciliationQuery(orderId, waypointId, scanType)) is { } result
                    ? Results.Ok(result) : Results.NotFound())
            .RequireAuthorization(Permissions.ScansListScan)
            .Produces<ScanReconciliationDto>()
            .WithSummary("Beklenen ve okutulan koli mutabakatı (eksik/fazla)");
    }

    public sealed record ScanBody(
        string Barcode, ParcelScanType ScanType, Guid? WaypointId, double? Latitude, double? Longitude);
}
