using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Notifications;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Bildirim merkezi uçları. Gönderim ayrı bir izne bağlı: SMS ücretli ve geri alınamaz,
/// geçmişi görebilen herkesin müşteriye mesaj atabilmesi gerekmez.
/// </summary>
public sealed class NotificationEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/notifications").WithTags("notifications").RequireAuthorization();

        // mine=true yalnızca bir anahtar; hangi kullanıcı olduğu istekten değil oturumdan
        // okunur, yoksa herkes başkasının bildirimlerini isteyebilirdi.
        group.MapGet("/", async (
                ISender sender, int page = 1, int pageSize = 20,
                NotificationChannel? channel = null, NotificationStatus? status = null,
                bool unreadOnly = false, bool mine = false) =>
                TypedResults.Ok(await sender.Send(
                    new GetNotificationsQuery(page, pageSize, channel, status, unreadOnly, mine))))
            .RequireAuthorization(Permissions.NotificationsListNotification)
            .Produces<PaginatedResult<NotificationDto>>()
            .WithSummary("Bildirim geçmişi");

        group.MapPost("/{id:guid}/read", async (Guid id, ISender sender) =>
                await sender.Send(new MarkNotificationReadCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.NotificationsListNotification)
            .WithSummary("Okundu işaretle");

        group.MapPost("/retry", async (ISender sender, int limit = 50) =>
                TypedResults.Ok(await sender.Send(new RetryNotificationsCommand(limit))))
            .RequireAuthorization(Permissions.NotificationsSendNotification)
            .Produces<NotificationResult>()
            .WithSummary("Başarısız bildirimleri yeniden dene");

        // ── Şablonlar ───────────────────────────────────────────────────────────
        group.MapGet("/templates", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetNotificationTemplatesQuery())))
            .RequireAuthorization(Permissions.NotificationsManageTemplate)
            .Produces<IReadOnlyList<NotificationTemplateDto>>()
            .WithSummary("Bildirim şablonları");

        group.MapPut("/templates", async (TemplateBody body, ISender sender) =>
                TypedResults.Ok(await sender.Send(new UpsertNotificationTemplateCommand(
                    body.Event, body.Channel, body.Body, body.Subject))))
            .RequireAuthorization(Permissions.NotificationsManageTemplate)
            .WithSummary("Şablon tanımla veya güncelle");

        // ── Tercihler ───────────────────────────────────────────────────────────
        group.MapGet("/preferences", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetNotificationPreferencesQuery())))
            .RequireAuthorization(Permissions.NotificationsListNotification)
            .Produces<IReadOnlyList<NotificationPreferenceDto>>()
            .WithSummary("Olay bazlı kanal tercihleri (kayıt yoksa varsayılan döner)");

        group.MapPut("/preferences", async (PreferenceBody body, ISender sender) =>
                await sender.Send(new UpdateNotificationPreferenceCommand(
                    body.Event, body.EmailEnabled, body.SmsEnabled, body.PushEnabled, body.InAppEnabled))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.NotificationsManagePreference)
            .WithSummary("Kanal tercihini güncelle");

        // ── Sipariş bağlamı ─────────────────────────────────────────────────────
        routes.MapPost("/int/v1/orders/{orderId:guid}/notify",
                async (Guid orderId, NotifyBody body, ISender sender) =>
                    TypedResults.Ok(await sender.Send(new SendOrderNotificationCommand(orderId, body.Event))))
            .WithTags("notifications")
            .RequireAuthorization(Permissions.NotificationsSendNotification)
            .Produces<NotificationResult>()
            .WithSummary("Sipariş için elle bildirim gönder");
    }

    public sealed record TemplateBody(
        NotificationEvent Event, NotificationChannel Channel, string Body, string? Subject);

    public sealed record PreferenceBody(
        NotificationEvent Event, bool EmailEnabled, bool SmsEnabled, bool PushEnabled, bool InAppEnabled);

    public sealed record NotifyBody(NotificationEvent Event);
}
