using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.ServiceRates;
using Rota.Application.Features.ServiceRates.CreateServiceRate;
using Rota.Application.Features.ServiceRates.DeleteServiceRate;
using Rota.Application.Features.ServiceRates.GetServiceRate;
using Rota.Application.Features.ServiceRates.GetServiceRates;
using Rota.Application.Features.ServiceRates.UpdateServiceRate;
using Rota.Domain.Enums;

namespace Rota.Api.Endpoints;

/// <summary>Tarife (fiyatlandırma yapılandırması) uçları (konsol).</summary>
public sealed class ServiceRatesEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/service-rates").WithTags("service-rates").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20) =>
                TypedResults.Ok(await sender.Send(new GetServiceRatesQuery(page, pageSize))))
            .RequireAuthorization(Permissions.FleetOpsListServiceRate)
            .Produces<PaginatedResult<ServiceRateDto>>()
            .WithSummary("Tarifeleri listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetServiceRateQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewServiceRate)
            .Produces<ServiceRateDetailDto>()
            .WithSummary("Tarife detayı (kademeli + koli ücretleriyle)");

        group.MapPost("/", async (CreateServiceRateCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.FleetOpsCreateServiceRate)
            .WithSummary("Tarife oluştur");

        // Güncelleme yoktu: fiyat değiştirmenin tek yolu silip yeniden yaratmaktı ve bu,
        // tarifeye bağlı kayıtların izini koparıyordu. Verilmiş teklifler tutarlarını
        // kendi içlerinde sakladığı için yerinde güncelleme geçmişi bozmuyor.
        group.MapPut("/{id:guid}", async (Guid id, UpdateRateBody body, ISender sender) =>
                await sender.Send(new UpdateServiceRateCommand(
                    id, body.ServiceName, body.Method, body.BaseFee, body.PerUnitFee,
                    body.PerUnitType, body.ServiceType, body.EstimatedDays, body.Cod, body.Peak,
                    body.Fees, body.ParcelFees))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateServiceRate)
            .WithSummary("Tarife güncelle");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteServiceRateCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsDeleteServiceRate)
            .WithSummary("Tarife sil");
    }

    /// <summary>
    /// Güncelleme gövdesi; kimlik yoldan geliyor.
    ///
    /// <para><c>Cod</c> ve <c>Peak</c> verilmezse ilgili ücret <b>kaldırılır</b>. Gövde
    /// tarifenin tam hâlini anlatıyor: "verilmeyeni koru" deseydi ücreti kapatmanın yolu
    /// yine olmazdı.</para>
    /// </summary>
    public sealed record UpdateRateBody(
        string ServiceName, RateCalculationMethod Method, long? BaseFee, long? PerUnitFee,
        string? PerUnitType, string? ServiceType = null, int? EstimatedDays = null,
        CodConfigInput? Cod = null, PeakConfigInput? Peak = null,
        IReadOnlyList<RateFeeInput>? Fees = null, IReadOnlyList<ParcelFeeInput>? ParcelFees = null);
}
