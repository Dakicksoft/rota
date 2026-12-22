using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Manifests;
using Rota.Application.Features.Manifests.Editing;
using Rota.Application.Features.Manifests.GetManifest;
using Rota.Application.Features.Manifests.GetManifestRoute;
using Rota.Application.Features.Manifests.GetManifests;
using Rota.Application.Features.Manifests.Lifecycle;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>Sefer planı (manifest) uçları (konsol) — liste/detay + yaşam döngüsü + durak işaretleme.</summary>
public sealed class ManifestsEndpointRegistrar : IEndpointRegistrar
{
    public sealed record MarkStopRequest(string Action);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/manifests").WithTags("manifests").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, string? status = null) =>
                TypedResults.Ok(await sender.Send(new GetManifestsQuery(page, pageSize, status))))
            .RequireAuthorization(Permissions.FleetOpsListManifest)
            .Produces<PaginatedResult<ManifestDto>>()
            .WithSummary("Sefer planlarını listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetManifestQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewManifest)
            .Produces<ManifestDetailDto>()
            .WithSummary("Sefer planı detayı (duraklarla)");

        // Haritada çizilecek rota: duraklar kayıtlı sırayla rotalama servisine verilir.
        // Servise ulaşılamazsa geometrisiz sonuç döner (istemci düz çizgiye düşer), hata değil.
        group.MapGet("/{id:guid}/route", async (Guid id, ISender sender) =>
                await sender.Send(new GetManifestRouteQuery(id)) is { } route
                    ? Results.Ok(route)
                    : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewManifest)
            .Produces<ManifestRouteDto>()
            .WithSummary("Seferin karayolu rota geometrisi (harita için)");

        // Elle sefer oluşturma: sevkiyatçı sipariş ve sırayı kendisi seçer, optimizer devreye
        // girmez. Alım durakları rotanın başına otomatik eklenir.
        group.MapPost("/", async (CreateManifestBody body, ISender sender) =>
            {
                var result = await sender.Send(new CreateManifestCommand(
                    body.DriverId, body.VehicleId, body.OrderIds, body.ScheduledDate, body.Notes));

                return result.Succeeded
                    ? Results.Ok(new { id = result.ManifestId, warnings = result.Warnings ?? [] })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Seçili siparişlerden elle sefer planı oluştur");

        group.MapPut("/{id:guid}/assignment", async (Guid id, ReassignBody body, ISender sender) =>
            {
                var result = await sender.Send(new ReassignManifestCommand(id, body.DriverId, body.VehicleId));

                if (result.Succeeded) return Results.NoContent();
                if (result.NotFound) return Results.NotFound();
                return Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Taslak seferin sürücü/aracını değiştir");

        group.MapPut("/{id:guid}/stops/order", async (Guid id, ReorderStopsBody body, ISender sender) =>
            {
                var result = await sender.Send(new ReorderManifestStopsCommand(id, body.StopIds));

                if (result.Succeeded) return Results.NoContent();
                if (result.NotFound) return Results.NotFound();
                return Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Taslak seferin duraklarını yeniden sırala");

        group.MapPost("/{id:guid}/start", async (Guid id, ISender sender, bool force = false) =>
                await StartAsync(sender, id, force))
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Seferi başlat (belge kontrolünden geçer; force=true ile zorlanır)");

        // Complete/cancel/mark durum makinesince korunur: geçersiz geçiş domain'de
        // InvalidOperationException fırlatır ve 422 olarak döner.
        group.MapPost("/{id:guid}/complete", async (Guid id, ISender sender) =>
                await GuardedAsync(async () =>
                    await sender.Send(new CompleteManifestCommand(id)) ? Results.NoContent() : Results.NotFound()))
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Seferi tamamla");

        group.MapPost("/{id:guid}/cancel", async (Guid id, ISender sender) =>
                await GuardedAsync(async () =>
                    await sender.Send(new CancelManifestCommand(id)) ? Results.NoContent() : Results.NotFound()))
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Seferi iptal et");

        group.MapPost("/stops/{stopId:guid}/mark", async (Guid stopId, MarkStopRequest body, ISender sender) =>
                await GuardedAsync(async () =>
                    await sender.Send(new MarkManifestStopCommand(stopId, body.Action)) ? Results.NoContent() : Results.NotFound()))
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Durak işaretle (arrived/completed/skipped)");

        // ── Konsolidasyon (Adım 3) ──────────────────────────────────────────────
        // Parsiyel taşımanın çekirdeği: hangi siparişler aynı araçta ve sefer maliyeti
        // aralarında nasıl paylaşılıyor.

        group.MapGet("/{id:guid}/load", async (Guid id, ISender sender) =>
                await sender.Send(new GetManifestLoadQuery(id)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewManifest)
            .Produces<ManifestLoadDto>()
            .WithSummary("Seferdeki siparişler, yük toplamları ve maliyet payları");

        group.MapPost("/{id:guid}/orders", async (Guid id, Guid orderId, ISender sender) =>
            {
                var result = await sender.Send(new AddOrderToManifestCommand(id, orderId));
                return result.Succeeded
                    ? Results.Ok(new
                    {
                        id = result.ManifestOrderId,
                        totalWeightKg = result.TotalWeightKg,
                        capacityUsedPercent = result.CapacityUsedPercent,
                        warnings = result.Warnings ?? [],
                    })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Sefere sipariş ekle (konsolidasyon)");

        group.MapDelete("/{id:guid}/orders/{orderId:guid}", async (Guid id, Guid orderId, ISender sender) =>
            {
                try
                {
                    return await sender.Send(new RemoveOrderFromManifestCommand(id, orderId))
                        ? Results.NoContent() : Results.NotFound();
                }
                catch (InvalidOperationException ex)
                {
                    return Results.UnprocessableEntity(new { error = ex.Message });
                }
            })
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Siparişi seferden çıkar");

        group.MapPut("/{id:guid}/costing", async (Guid id, ManifestCostingBody body, ISender sender) =>
                await sender.Send(new SetManifestCostingCommand(id, body.LinehaulCost, body.Basis, body.Mode))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Sefer maliyetini ve paylaştırma ölçüsünü belirle");

        group.MapGet("/{id:guid}/allocation/preview", async (
                Guid id, ISender sender, long? cost = null, CostAllocationBasis? basis = null) =>
                await sender.Send(new PreviewManifestAllocationQuery(id, cost, basis)) is { } summary
                    ? Results.Ok(summary) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewManifest)
            .Produces<AllocationSummary>()
            .WithSummary("Maliyet paylaştırma önizlemesi (kaydetmez)");

        group.MapPost("/{id:guid}/allocation", async (Guid id, ISender sender) =>
                await sender.Send(new AllocateManifestCostCommand(id)) is { } summary
                    ? Results.Ok(summary) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .Produces<AllocationSummary>()
            .WithSummary("Sefer maliyetini siparişlere paylaştır ve kaydet");
    }

    public sealed record ManifestCostingBody(
        long LinehaulCost, CostAllocationBasis Basis, TransportMode? Mode);

    public sealed record CreateManifestBody(
        Guid DriverId, Guid? VehicleId, IReadOnlyList<Guid> OrderIds,
        DateTime? ScheduledDate, string? Notes);

    public sealed record ReassignBody(Guid DriverId, Guid? VehicleId);

    public sealed record ReorderStopsBody(IReadOnlyList<Guid> StopIds);

    /// <summary>Durum makinesi ihlallerini (domain guard'ları) 422'ye çevirir.</summary>
    private static async Task<IResult> GuardedAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (InvalidOperationException ex)
        {
            return Results.UnprocessableEntity(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Belge engeli 409 döner: istek geçerlidir ama aracın/sürücünün durumu izin vermez.
    /// İstemci gerekçeleri gösterip kullanıcıya zorlama seçeneği sunar.
    /// </summary>
    private static async Task<IResult> StartAsync(ISender sender, Guid id, bool force)
    {
        var result = await sender.Send(new StartManifestCommand(id, force));

        if (result.Started) return Results.NoContent();
        if (result.NotFound) return Results.NotFound();

        return Results.Conflict(new { error = "Belge engeli", blockers = result.Blockers });
    }
}
