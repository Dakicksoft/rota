using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.DespatchAdvices;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// e-İrsaliye uçları. Belge sevkiyat anında düzenlenir ve malla birlikte yola çıkar;
/// faturadan bağımsızdır, o yüzden <c>/ledger</c> altında değil kendi grubunda.
/// </summary>
public sealed class DespatchAdviceEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/despatch-advices")
            .WithTags("despatch-advices")
            .RequireAuthorization();

        group.MapGet("/", async (ISender sender,
                int page = 1, int pageSize = 20, DespatchAdviceStatus? status = null, Guid? orderId = null) =>
                TypedResults.Ok(await sender.Send(new GetDespatchAdvicesQuery(page, pageSize, status, orderId))))
            .RequireAuthorization(Permissions.DespatchListAdvice)
            .Produces<PaginatedResult<DespatchAdviceDto>>()
            .WithSummary("İrsaliyeleri listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetDespatchAdviceQuery(id)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.DespatchListAdvice)
            .Produces<DespatchAdviceDetailDto>()
            .WithSummary("İrsaliye detayı (kalemlerle)");

        group.MapPost("/from-order", async (Guid orderId, ISender sender, DateTime? despatchedAt = null) =>
                await sender.Send(new CreateDespatchAdviceFromOrderCommand(orderId, despatchedAt)) is { } id
                    ? Results.Ok(new { id })
                    : Results.UnprocessableEntity(new
                    {
                        error = "İrsaliye üretilemedi — siparişin alıcısı ya da mükellef VKN'si eksik olabilir.",
                    }))
            .RequireAuthorization(Permissions.DespatchCreateAdvice)
            .WithSummary("Siparişten sevk irsaliyesi üret");

        group.MapPut("/{id:guid}/transport", async (
                Guid id, UpdateDespatchTransportBody body, ISender sender) =>
            {
                try
                {
                    return await sender.Send(new UpdateDespatchTransportCommand(
                        id, body.VehiclePlate, body.DriverFirstName, body.DriverLastName,
                        body.DriverTckn, body.TrailerPlate))
                        ? Results.NoContent() : Results.NotFound();
                }
                catch (InvalidOperationException ex)
                {
                    // Gönderilmiş belge değiştirilemez — entity invariant'ı.
                    return Results.UnprocessableEntity(new { error = ex.Message });
                }
            })
            .RequireAuthorization(Permissions.DespatchManageAdvice)
            .WithSummary("Araç ve şoför bilgisini güncelle");

        group.MapGet("/{id:guid}/xml", async (Guid id, ISender sender) =>
                await sender.Send(new GetDespatchAdviceXmlQuery(id)) is { } xml
                    ? Results.Text(xml, "application/xml") : Results.NotFound())
            .RequireAuthorization(Permissions.DespatchListAdvice)
            .WithSummary("UBL-TR 1.2 XML önizleme");

        group.MapPost("/{id:guid}/send", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new SendDespatchAdviceCommand(id));
                return result.Success
                    ? Results.Ok(new { ettn = result.Ettn, status = result.Status })
                    : Results.UnprocessableEntity(new { error = result.ErrorMessage });
            })
            .RequireAuthorization(Permissions.DespatchSendAdvice)
            .WithSummary("e-İrsaliyeyi GİB'e gönder");

        group.MapPost("/{id:guid}/cancel", async (Guid id, ISender sender) =>
            {
                try
                {
                    return await sender.Send(new CancelDespatchAdviceCommand(id))
                        ? Results.NoContent() : Results.NotFound();
                }
                catch (InvalidOperationException ex)
                {
                    return Results.UnprocessableEntity(new { error = ex.Message });
                }
            })
            .RequireAuthorization(Permissions.DespatchManageAdvice)
            .WithSummary("İrsaliyeyi iptal et (yalnızca gönderilmemiş belge)");
    }

    public sealed record UpdateDespatchTransportBody(
        string? VehiclePlate, string? DriverFirstName, string? DriverLastName,
        string? DriverTckn, string? TrailerPlate);
}
