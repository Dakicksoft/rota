using Mediator;
using Microsoft.AspNetCore.Mvc;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Portal;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

public sealed record LinkRequestBody(Guid OrderId);
public sealed record RejectRequestBody(string Reason);

/// <summary>
/// Konsoldaki müşteri talebi uçları (<c>/int/v1/shipment-requests</c>).
///
/// <para>Portaldan gelen talepler burada değerlendiriliyor. Talep siparişe otomatik
/// dönüşmüyor: müşteri adresini serbest metin yazıyor ve onu adres kaydına çevirmek
/// operatörün işi — yanlış koordinatlı bir adres rota optimizasyonunu ve teslimatı
/// doğrudan bozar.</para>
/// </summary>
public sealed class ShipmentRequestEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/shipment-requests")
            .WithTags("shipment-requests").RequireAuthorization();

        // Durum METİN olarak alınıyor, nullable enum olarak değil. İki sebep:
        //
        // 1. Varsayılan değeri olan nullable enum parametresi, OpenAPI belgesi üretilirken
        //    çöküyordu: üretici varsayılanı Int32 olarak kutulayıp geri çeviremiyor ve
        //    /openapi/v1.json 500 dönüyordu.
        // 2. Sunucu tarafında varsayılan uygulamak sessiz bir hataydı: istemci "tümü"
        //    demek için parametreyi hiç göndermiyor, sunucu ise Pending varsayıyordu —
        //    yani "Tümü" süzgeci yalnızca bekleyenleri gösterirdi.
        //
        // Artık parametre yoksa TÜM durumlar dönüyor; hangi süzgecin uygulanacağına
        // çağıran karar veriyor.
        group.MapGet("/", async (ISender sender,
                int page = 1, int pageSize = 20, string? status = null) =>
            {
                ShipmentRequestStatus? parsed = null;

                if (!string.IsNullOrWhiteSpace(status))
                {
                    // Tanınmayan değer sessizce yok sayılmıyor: kullanıcı bir süzgeç
                    // istedi ve tüm kayıtları görmek onun beklediği şey değil.
                    if (!Enum.TryParse<ShipmentRequestStatus>(status, ignoreCase: true, out var value))
                        return Results.BadRequest(new { error = $"Bilinmeyen durum: {status}" });

                    parsed = value;
                }

                return Results.Ok(await sender.Send(new GetShipmentRequestsQuery(
                    page, Math.Clamp(pageSize, 1, 100), parsed)));
            })
            .RequireAuthorization(Permissions.RequestsListRequest)
            .Produces<PaginatedResult<ReviewShipmentRequestDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithSummary("Müşteri taşıma taleplerini listele")
            .WithDescription("status verilmezse tüm durumlar döner; Pending, Converted, Rejected, Canceled.");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetShipmentRequestQuery(id)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.RequestsListRequest)
            .Produces<ReviewShipmentRequestDto>()
            .WithSummary("Talep detayı")
            .WithDescription("Sipariş oluşturma ekranı, talepten gelindiğinde formu bununla dolduruyor.");

        group.MapGet("/pending-count", async (ISender sender) =>
                Results.Ok(new { count = await sender.Send(new GetPendingRequestCountQuery()) }))
            .RequireAuthorization(Permissions.RequestsListRequest)
            .WithSummary("Bekleyen talep sayısı");

        group.MapPost("/{id:guid}/link-order", async (
                Guid id, [FromBody] LinkRequestBody body, ISender sender) =>
            {
                var result = await sender.Send(new LinkShipmentRequestToOrderCommand(id, body.OrderId));

                return result.Ok
                    ? Results.NoContent()
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.RequestsManageRequest)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithSummary("Talebi oluşturulan siparişe bağla");

        group.MapPost("/{id:guid}/reject", async (
                Guid id, [FromBody] RejectRequestBody body, ISender sender) =>
            {
                var result = await sender.Send(new RejectShipmentRequestCommand(id, body.Reason));

                return result.Ok
                    ? Results.NoContent()
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.RequestsManageRequest)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithSummary("Talebi reddet")
            .WithDescription("Gerekçe zorunlu; müşteriye portalda gösterilir.");
    }
}
