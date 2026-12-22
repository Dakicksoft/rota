using Mediator;
using Microsoft.AspNetCore.Mvc;
using Rota.Application.Common.Models;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.LoadPlans;
using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Api.Endpoints;

/// <summary>
/// Yükleme planı uçları. Plan üç kaynaktan üretilebilir: serbest kalem listesi, tek sipariş
/// veya bir sefer planındaki (manifest) tüm siparişler.
/// </summary>
public sealed class LoadPlansEndpointRegistrar : IEndpointRegistrar
{
    private const int MaxCargoSheetBytes = 5 * 1024 * 1024;

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/load-plans").WithTags("load-plans").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20,
                Guid? vehicleId = null, LoadPlanSource? source = null) =>
                TypedResults.Ok(await sender.Send(new GetLoadPlansQuery(page, pageSize, vehicleId, source))))
            .RequireAuthorization(Permissions.FleetOpsListLoadPlan)
            .Produces<PaginatedResult<LoadPlanDto>>()
            .WithSummary("Yükleme planlarını listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetLoadPlanQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsListLoadPlan)
            .Produces<LoadPlanDetailDto>()
            .WithSummary("Plan detayı (yerleşim koordinatlarıyla)");

        group.MapGet("/for-source", async (LoadPlanSource source, Guid sourceId, ISender sender) =>
                await sender.Send(new GetLoadPlanForSourceQuery(source, sourceId)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsListLoadPlan)
            .Produces<LoadPlanDetailDto>()
            .WithSummary("Sipariş/sefer için en güncel plan");

        group.MapPost("/manual", async (CreateManualLoadPlanCommand command, ISender sender) =>
                await sender.Send(command) is { } id
                    ? Results.Ok(new { id })
                    : Results.UnprocessableEntity(new { error = "Araç bulunamadı veya yük alanı ölçüsü tanımlı değil." }))
            .RequireAuthorization(Permissions.FleetOpsCreateLoadPlan)
            .WithSummary("Serbest kalem listesinden plan üret");

        // Plan kaydetmez; aday başına tam planlama koştuğu için plan üretme yetkisi ister.
        group.MapPost("/compare-vehicles", async (CompareVehiclesQuery query, ISender sender) =>
                await sender.Send(query) is { } comparison
                    ? Results.Ok(comparison)
                    : Results.UnprocessableEntity(new { error = "Yük bulunamadı ya da ölçülü kalem yok." }))
            .RequireAuthorization(Permissions.FleetOpsCreateLoadPlan)
            .Produces<VehicleComparisonDto>()
            .WithSummary("Aynı yükü filodaki araçlarda ve kasa şablonlarında dene");

        group.MapGet("/pallet-types", () => TypedResults.Ok(PalletStandards.All))
            .RequireAuthorization(Permissions.FleetOpsListLoadPlan)
            .WithSummary("Palet standartları");

        // Araç karşılaştırması gibi plan kaydetmez ama tam planlama koşar.
        group.MapPost("/compare-pallets", async (ComparePalletsQuery query, ISender sender) =>
                await sender.Send(query) is { } comparison
                    ? Results.Ok(comparison)
                    : Results.UnprocessableEntity(new { error = "Yük ya da araç bulunamadı." }))
            .RequireAuthorization(Permissions.FleetOpsCreateLoadPlan)
            .Produces<IReadOnlyList<PalletFitDto>>()
            .WithSummary("Aynı yükü bütün palet standartlarıyla dene");

        group.MapPost("/from-order", async (
                    Guid orderId, Guid vehicleId, ISender sender,
                    double? minSupportRatio, int? gapMm, LoadingMode? mode, RouteStrictness? strictness, SearchDepth? depth,
                    [FromBody] PalletizingOptions? palletizing = null) =>
                await sender.Send(new CreateLoadPlanFromOrderCommand(
                    orderId, vehicleId, Options(minSupportRatio, gapMm, mode, strictness, depth), palletizing)) is { } id
                    ? Results.Ok(new { id })
                    : Results.UnprocessableEntity(new { error = "Sipariş/araç bulunamadı ya da ölçülü koli yok." }))
            .RequireAuthorization(Permissions.FleetOpsCreateLoadPlan)
            .WithSummary("Siparişin kolilerinden plan üret");

        group.MapPost("/from-manifest", async (
                    Guid manifestId, ISender sender, Guid? vehicleId,
                    double? minSupportRatio, int? gapMm, LoadingMode? mode, RouteStrictness? strictness, SearchDepth? depth,
                    [FromBody] ManifestPlanBody? body = null) =>
                await sender.Send(new CreateLoadPlanFromManifestCommand(
                    manifestId, vehicleId, Options(minSupportRatio, gapMm, mode, strictness, depth),
                    body?.Palletizing, body?.Orders)) is { } id
                    ? Results.Ok(new { id })
                    : Results.UnprocessableEntity(new { error = "Sefer planı/araç bulunamadı ya da ölçülü koli yok." }))
            .RequireAuthorization(Permissions.FleetOpsCreateLoadPlan)
            .WithSummary("Sefer planındaki siparişlerden plan üret");

        group.MapGet("/cargo-template", (ICargoSheetService sheets) => Results.File(
                sheets.CreateTemplate(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "yuk-listesi.xlsx"))
            .RequireAuthorization(Permissions.FleetOpsListLoadPlan)
            .WithSummary("Yük listesi Excel şablonu");

        // Dosya yalnız okunur, saklanmaz; kalemler ekrana döner ve kullanıcı onaylayınca planlanır.
        group.MapPost("/cargo-import", (IFormFile? file, string? unit, ICargoSheetService sheets) =>
            {
                if (file is null || file.Length == 0)
                    return Results.BadRequest(new { error = "Dosya gerekli ('file' alanı)." });
                if (file.Length > MaxCargoSheetBytes)
                    return Results.BadRequest(new { error = "Yük listesi en fazla 5 MB olabilir." });

                using var stream = file.OpenReadStream();
                return Results.Ok(sheets.Read(stream, unit is "cm" or "m" ? unit : "mm"));
            })
            .RequireAuthorization(Permissions.FleetOpsCreateLoadPlan)
            .DisableAntiforgery()
            .Produces<CargoSheetResult>()
            .WithSummary("Excel'den yük listesi oku")
            .WithDescription("multipart/form-data; alan adı 'file'. ?unit= başlıkta birim yoksa kullanılır (mm, cm, m).");

        group.MapPost("/split", async (SplitLoadCommand command, ISender sender) =>
                await sender.Send(command) is { } result
                    ? Results.Ok(result)
                    : Results.UnprocessableEntity(new { error = "Ölçülü koli yok ya da hiçbir araca yük yerleşmedi." }))
            .RequireAuthorization(Permissions.FleetOpsCreateLoadPlan)
            .Produces<SplitLoadResult>()
            .WithSummary("Yükü gerektiği kadar araca böl; araç başına bir plan");

        group.MapGet("/split/{groupId:guid}", async (Guid groupId, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetSplitPlansQuery(groupId))))
            .RequireAuthorization(Permissions.FleetOpsListLoadPlan)
            .Produces<IReadOnlyList<SplitPlanDto>>()
            .WithSummary("Bölünmüş yükün araçları");

        group.MapGet("/manifest-cargo", async (Guid manifestId, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetManifestCargoQuery(manifestId))))
            .RequireAuthorization(Permissions.FleetOpsListLoadPlan)
            .Produces<IReadOnlyList<ManifestCargoOrderDto>>()
            .WithSummary("Seferdeki siparişlerin yükü ve teslim sırası");

        // Elle taşıma/döndürme (3B görünümden sürükle-bırak). Geometri sunucuda yeniden
        // doğrulanır — istemcideki önizleme yalnızca kullanıcı deneyimi içindir.
        group.MapPut("/{id:guid}/items/{itemId:guid}",
                async (Guid id, Guid itemId, UpdateItemPlacementCommand command, ISender sender) =>
                await sender.Send(command with { PlanId = id, ItemId = itemId }) is { } result
                    ? result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result)
                    : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateLoadPlan)
            .Produces<UpdateItemPlacementResult>()
            .WithSummary("Parçayı elle taşı ya da 90° döndür");

        // Rampada yükleme takibi: yüklendi işareti, kim ve ne zaman sunucuda yazılır.
        group.MapPost("/{id:guid}/loaded", async (Guid id, LoadedBody body, ISender sender) =>
                await sender.Send(new SetItemsLoadedCommand(id, body.ItemIds, body.Loaded)) is { } detail
                    ? Results.Ok(detail)
                    : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateLoadPlan)
            .Produces<LoadPlanDetailDto>()
            .WithSummary("Kalemleri yüklendi işaretle ya da işareti geri al");

        // ── Elle düzenleme: sabitle, rampa, otomatiğe dön, geri al ──────────────────────
        static IResult Edit(LoadPlanEditResult? result) => result is null
            ? Results.NotFound()
            : result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);

        group.MapPost("/{id:guid}/pinned", async (Guid id, PinnedBody body, ISender sender) =>
                Edit(await sender.Send(new SetItemsPinnedCommand(id, body.ItemIds, body.Pinned))))
            .RequireAuthorization(Permissions.FleetOpsUpdateLoadPlan)
            .Produces<LoadPlanEditResult>()
            .WithSummary("Kalemleri sabitle ya da sabitlemeyi kaldır");

        group.MapPost("/{id:guid}/ramp", async (Guid id, ItemsBody body, ISender sender) =>
                Edit(await sender.Send(new MoveItemsToRampCommand(id, body.ItemIds))))
            .RequireAuthorization(Permissions.FleetOpsUpdateLoadPlan)
            .Produces<LoadPlanEditResult>()
            .WithSummary("Kalemleri kasadan çıkarıp rampaya indir");

        group.MapPost("/{id:guid}/ramp/load", async (Guid id, ItemsBody body, ISender sender) =>
                Edit(await sender.Send(new LoadItemsFromRampCommand(id, body.ItemIds))))
            .RequireAuthorization(Permissions.FleetOpsUpdateLoadPlan)
            .Produces<LoadPlanEditResult>()
            .WithSummary("Rampadaki kalemleri kasada boş yere geri al");

        group.MapPost("/{id:guid}/replan", async (Guid id, ISender sender) =>
                Edit(await sender.Send(new ReplanAroundPinnedCommand(id))))
            .RequireAuthorization(Permissions.FleetOpsUpdateLoadPlan)
            .Produces<LoadPlanEditResult>()
            .WithSummary("Sabitlenenlere dokunmadan geri kalanı yeniden yerleştir (otomatiğe dön)");

        group.MapPut("/{id:guid}/layout", async (Guid id, LayoutBody body, ISender sender) =>
                Edit(await sender.Send(new RestoreLayoutCommand(id, body.Items))))
            .RequireAuthorization(Permissions.FleetOpsUpdateLoadPlan)
            .Produces<LoadPlanEditResult>()
            .WithSummary("Önceki yerleşimi geri yükle (geri al)");

        group.MapGet("/{id:guid}/work-order", async (Guid id, ISender sender) =>
                await sender.Send(new GetWorkOrderQuery(id)) is { } workOrder ? Results.Ok(workOrder) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsListLoadPlan)
            .Produces<WorkOrderDto>()
            .WithSummary("Planın iş emri alanları; kayıt yoksa araç ve seferden öneri");

        group.MapPut("/{id:guid}/work-order", async (Guid id, LoadPlanWorkOrder body, ISender sender) =>
                await sender.Send(new SaveWorkOrderCommand(id, body)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateLoadPlan)
            .WithSummary("İş emri alanlarını planla sakla");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteLoadPlanCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsDeleteLoadPlan)
            .WithSummary("Plan sil");

        // ── Araç yük alanı ──────────────────────────────────────────────────────
        var vehicles = routes.MapGroup("/int/v1/vehicles").WithTags("vehicles").RequireAuthorization();

        vehicles.MapGet("/cargo-body-presets", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetCargoBodyPresetsQuery())))
            .RequireAuthorization(Permissions.FleetOpsListVehicle)
            .Produces<IReadOnlyList<CargoBodyPresetDto>>()
            .WithSummary("Hazır kasa şablonları (tır, kamyon, konteyner…)");

        vehicles.MapPut("/{id:guid}/cargo-body", async (Guid id, SetVehicleCargoBodyCommand command, ISender sender) =>
                await sender.Send(command with { VehicleId = id })
                    ? Results.NoContent()
                    : Results.UnprocessableEntity(new { error = "Araç bulunamadı veya şablon geçersiz." }))
            .RequireAuthorization(Permissions.FleetOpsUpdateVehicle)
            .WithSummary("Aracın yük alanı ölçülerini ayarla");

        vehicles.MapGet("/{id:guid}/axles", async (Guid id, ISender sender) =>
                await sender.Send(new GetVehicleAxlesQuery(id)) is { } axles ? Results.Ok(axles) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsListVehicle)
            .Produces<VehicleAxlesDto>()
            .WithSummary("Aracın aks geometrisi, dingil bölgeleri ve yük sınırları");

        vehicles.MapPut("/{id:guid}/axles", async (Guid id, SetVehicleAxlesCommand command, ISender sender) =>
                await sender.Send(command with { VehicleId = id }) switch
                {
                    { Found: false } => Results.NotFound(),
                    { Error: { } error } => Results.UnprocessableEntity(new { error }),
                    _ => Results.NoContent(),
                })
            .RequireAuthorization(Permissions.FleetOpsUpdateVehicle)
            .WithSummary("Aracın aks geometrisini, dingil bölgelerini ve yük sınırlarını ayarla");
    }

    /// <summary>Sorgu dizesindeki seçenekler; hiçbiri verilmemişse varsayılan (null).</summary>
    private static PackingOptions? Options(
        double? minSupportRatio, int? gapMm, LoadingMode? mode, RouteStrictness? strictness,
        SearchDepth? depth) =>
        minSupportRatio is null && gapMm is null && mode is null && strictness is null && depth is null
            ? null
            : new PackingOptions
            {
                MinSupportRatio = minSupportRatio ?? PackingOptions.DefaultMinSupportRatio,
                GapMm = gapMm ?? 0,
                Mode = mode ?? LoadingMode.Route,
                RouteStrictness = strictness ?? RouteStrictness.Strict,
                SearchDepth = depth ?? SearchDepth.Balanced,
            };

    /// <summary>Seferden plan: paletleme ile dahil edilecek siparişler ve sıraları; ikisi de isteğe bağlı.</summary>
    public sealed record ManifestPlanBody(
        PalletizingOptions? Palletizing = null, List<ManifestOrderChoice>? Orders = null);

    public sealed record LoadedBody(List<Guid> ItemIds, bool Loaded);
    public sealed record PinnedBody(List<Guid> ItemIds, bool Pinned);
    public sealed record ItemsBody(List<Guid> ItemIds);
    public sealed record LayoutBody(List<ItemLayout> Items);
}
