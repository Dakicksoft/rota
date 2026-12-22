using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Webhooks;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Webhook uçları. Adres tanımlama ayrı bir izne bağlı: webhook operasyon verisini
/// dışarı akıtır, adresi belirleyen kişi verinin nereye gideceğine karar vermiş olur.
/// </summary>
public sealed class WebhookEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/webhooks").WithTags("webhooks").RequireAuthorization();

        group.MapGet("/events", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetWebhookEventCatalogQuery())))
            .RequireAuthorization(Permissions.WebhooksListEndpoint)
            .Produces<IReadOnlyList<string>>()
            .WithSummary("Abone olunabilecek olaylar");

        group.MapGet("/endpoints", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetWebhookEndpointsQuery())))
            .RequireAuthorization(Permissions.WebhooksListEndpoint)
            .Produces<IReadOnlyList<WebhookEndpointDto>>()
            .WithSummary("Webhook uçları");

        group.MapPost("/endpoints", async (EndpointBody body, ISender sender) =>
                TypedResults.Ok(await sender.Send(
                    new CreateWebhookEndpointCommand(body.Url, body.Events, body.Description))))
            .RequireAuthorization(Permissions.WebhooksManageEndpoint)
            .Produces<CreateWebhookEndpointResult>()
            .WithSummary("Uç tanımla (imza sırrı yalnızca bu yanıtta açık döner)");

        group.MapPut("/endpoints/{id:guid}", async (Guid id, EndpointBody body, ISender sender) =>
                await sender.Send(new UpdateWebhookEndpointCommand(id, body.Url, body.Events, body.Description))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.WebhooksManageEndpoint)
            .WithSummary("Ucun adresini ve aboneliklerini güncelle");

        group.MapPut("/endpoints/{id:guid}/active", async (Guid id, bool active, ISender sender) =>
                await sender.Send(new SetWebhookEndpointActiveCommand(id, active))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.WebhooksManageEndpoint)
            .WithSummary("Ucu aç/kapat (ardışık hata sonrası kapananı geri açar)");

        group.MapPost("/endpoints/{id:guid}/rotate-secret", async (Guid id, ISender sender) =>
                await sender.Send(new RotateWebhookSecretCommand(id)) is { } secret
                    ? Results.Ok(new { secret }) : Results.NotFound())
            .RequireAuthorization(Permissions.WebhooksManageEndpoint)
            .WithSummary("İmza sırrını yenile");

        group.MapPost("/endpoints/{id:guid}/ping", async (Guid id, ISender sender) =>
                TypedResults.Ok(await sender.Send(new PingWebhookEndpointCommand(id))))
            .RequireAuthorization(Permissions.WebhooksManageEndpoint)
            .Produces<WebhookPublishResult>()
            .WithSummary("Deneme olayı gönder");

        group.MapDelete("/endpoints/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteWebhookEndpointCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.WebhooksManageEndpoint)
            .WithSummary("Ucu sil (gönderim geçmişi korunur)");

        // ── Gönderimler ─────────────────────────────────────────────────────────
        group.MapGet("/deliveries", async (
                ISender sender, Guid? endpointId = null, WebhookDeliveryStatus? status = null,
                int page = 1, int pageSize = 25) =>
                TypedResults.Ok(await sender.Send(
                    new GetWebhookDeliveriesQuery(endpointId, status, page, pageSize))))
            .RequireAuthorization(Permissions.WebhooksListDelivery)
            .Produces<PaginatedResult<WebhookDeliveryDto>>()
            .WithSummary("Gönderim geçmişi");

        group.MapGet("/deliveries/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetWebhookDeliveryQuery(id)) is { } detail
                    ? Results.Ok(detail) : Results.NotFound())
            .RequireAuthorization(Permissions.WebhooksListDelivery)
            .Produces<WebhookDeliveryDetailDto>()
            .WithSummary("Gönderimin gövdesi ve yanıtı");

        group.MapPost("/deliveries/{id:guid}/redeliver", async (Guid id, ISender sender) =>
                await sender.Send(new RedeliverWebhookCommand(id))
                    ? Results.Accepted() : Results.NotFound())
            .RequireAuthorization(Permissions.WebhooksRedeliverDelivery)
            .WithSummary("Gönderimi yeniden kuyruğa al");

        group.MapPost("/deliveries/retry", async (ISender sender, int limit = 100) =>
                TypedResults.Ok(await sender.Send(new RetryDueWebhooksCommand(limit))))
            .RequireAuthorization(Permissions.WebhooksRedeliverDelivery)
            .Produces<WebhookPublishResult>()
            .WithSummary("Zamanı gelmiş bekleyen gönderimleri hemen dene");
    }

    public sealed record EndpointBody(string Url, string? Events, string? Description);
}
