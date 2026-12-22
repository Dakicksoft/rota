using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.FreightTariffs;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Navlun tarife matrisi uçları. Tarife tanımlama ayrı bir izne bağlı: fiyat matrisini
/// değiştiren kişi doğrudan cironun üzerine yazar.
/// </summary>
public sealed class FreightTariffEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/freight-tariffs").WithTags("freight").RequireAuthorization();

        group.MapGet("/", async (ISender sender, bool activeOnly = false) =>
                TypedResults.Ok(await sender.Send(new GetFreightTariffsQuery(activeOnly))))
            .RequireAuthorization(Permissions.FreightListTariff)
            .Produces<IReadOnlyList<FreightTariffDto>>()
            .WithSummary("Navlun tarifeleri");

        group.MapPost("/", async (TariffBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new CreateFreightTariffCommand(
                    body.Name, body.Currency ?? "TRY", body.CustomerId,
                    body.ValidFrom, body.ValidTo, body.Priority, body.Notes)) }))
            .RequireAuthorization(Permissions.FreightManageTariff)
            .WithSummary("Tarife oluştur");

        group.MapPut("/{id:guid}", async (Guid id, TariffBody body, ISender sender) =>
                await sender.Send(new UpdateFreightTariffCommand(
                    id, body.Name, body.Currency ?? "TRY", body.ValidFrom, body.ValidTo,
                    body.Priority, body.Notes, body.IsActive))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FreightManageTariff)
            .WithSummary("Tarifeyi güncelle");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteFreightTariffCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FreightManageTariff)
            .WithSummary("Tarifeyi sil (güzergâh ve kademeleriyle birlikte)");

        // ── Güzergâh satırları ──────────────────────────────────────────────────
        group.MapGet("/{tariffId:guid}/lanes", async (Guid tariffId, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetFreightLanesQuery(tariffId))))
            .RequireAuthorization(Permissions.FreightListTariff)
            .Produces<IReadOnlyList<FreightLaneDto>>()
            .WithSummary("Tarifenin güzergâh satırları ve kademeleri");

        group.MapPut("/{tariffId:guid}/lanes", async (Guid tariffId, LaneBody body, ISender sender) =>
                await sender.Send(new UpsertFreightLaneCommand(
                    tariffId, body.LaneId, body.OriginCity, body.DestinationCity, body.Basis,
                    body.Mode, body.MinimumCharge, body.TransitDays, body.Notes)) is { } id
                    ? Results.Ok(new { id }) : Results.NotFound())
            .RequireAuthorization(Permissions.FreightManageTariff)
            .WithSummary("Güzergâh satırı ekle veya güncelle");

        group.MapDelete("/lanes/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteFreightLaneCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FreightManageTariff)
            .WithSummary("Güzergâh satırını sil");

        // ── Kademeler ───────────────────────────────────────────────────────────
        group.MapPut("/lanes/{laneId:guid}/brackets", async (Guid laneId, BracketBody body, ISender sender) =>
                await sender.Send(new UpsertFreightBracketCommand(
                    laneId, body.BracketId, body.MinQuantity, body.MaxQuantity,
                    body.UnitPrice, body.FlatPrice)) is { } id
                    ? Results.Ok(new { id }) : Results.NotFound())
            .RequireAuthorization(Permissions.FreightManageTariff)
            .WithSummary("Miktar kademesi ekle veya güncelle");

        group.MapDelete("/brackets/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteFreightBracketCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FreightManageTariff)
            .WithSummary("Kademeyi sil");

        // ── Fiyat sorgusu ───────────────────────────────────────────────────────
        group.MapPost("/quote", async (QuoteBody body, ISender sender) =>
                TypedResults.Ok(await sender.Send(new QuoteFreightQuery(
                    body.OriginCity, body.DestinationCity, body.Mode, body.WeightKg,
                    body.VolumeM3, body.Desi, body.PalletCount, body.CustomerId, body.On))))
            .RequireAuthorization(Permissions.FreightQuoteTariff)
            .Produces<FreightQuoteResultDto>()
            .WithSummary("Güzergâh ve miktara göre navlun fiyatı çöz");
    }

    public sealed record TariffBody(
        string Name, string? Currency, Guid? CustomerId, DateOnly? ValidFrom, DateOnly? ValidTo,
        int Priority, string? Notes, bool IsActive = true);

    public sealed record LaneBody(
        Guid? LaneId, string? OriginCity, string? DestinationCity, FreightBasis Basis,
        TransportMode? Mode, long MinimumCharge, int? TransitDays, string? Notes);

    public sealed record BracketBody(
        Guid? BracketId, double MinQuantity, double? MaxQuantity, long UnitPrice, long? FlatPrice);

    public sealed record QuoteBody(
        string? OriginCity, string? DestinationCity, TransportMode? Mode,
        double WeightKg, double VolumeM3, double Desi, int PalletCount,
        Guid? CustomerId, DateOnly? On);
}
