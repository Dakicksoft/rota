using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Conversations;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Sürücü–operasyon sohbeti uçları. Sürücü kendi konuşmasına yazabilmeli, bu yüzden
/// mesaj gönderme ayrı bir izne bağlı ve sürücü rolüne de verilir.
/// </summary>
public sealed class ConversationEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/conversations")
            .WithTags("conversations").RequireAuthorization();

        group.MapGet("/", async (ISender sender, Guid? driverId = null, bool openOnly = true) =>
                TypedResults.Ok(await sender.Send(new GetConversationsQuery(driverId, openOnly))))
            .RequireAuthorization(Permissions.ChatListConversation)
            .Produces<IReadOnlyList<ConversationDto>>()
            .WithSummary("Konuşmalar (cevap bekleyenler üstte)");

        group.MapGet("/unread-count", async (ISender sender) =>
                TypedResults.Ok(new { count = await sender.Send(new GetUnreadConversationCountQuery()) }))
            .RequireAuthorization(Permissions.ChatListConversation)
            .WithSummary("Cevap bekleyen konuşma sayısı");

        group.MapGet("/{id:guid}/messages", async (Guid id, ISender sender, int limit = 100) =>
                TypedResults.Ok(await sender.Send(new GetConversationMessagesQuery(id, limit))))
            .RequireAuthorization(Permissions.ChatListConversation)
            .Produces<IReadOnlyList<ConversationMessageDto>>()
            .WithSummary("Konuşmanın mesajları (eskiden yeniye)");

        group.MapPost("/{id:guid}/read", async (Guid id, ISender sender, ChatAuthor reader = ChatAuthor.Operations) =>
                await sender.Send(new MarkConversationReadCommand(id, reader))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.ChatListConversation)
            .WithSummary("Okundu işaretle");

        group.MapPut("/{id:guid}/closed", async (Guid id, bool closed, ISender sender) =>
                await sender.Send(new SetConversationClosedCommand(id, closed))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.ChatSendMessage)
            .WithSummary("Konuşmayı kapat/aç");

        // ── Sürücü bağlamı ──────────────────────────────────────────────────────
        routes.MapPost("/int/v1/drivers/{driverId:guid}/messages",
                async (Guid driverId, MessageBody body, ISender sender) =>
                    await sender.Send(new SendChatMessageCommand(
                        driverId, body.Body, body.Author, body.OrderId, body.AttachmentFileId,
                        body.Latitude, body.Longitude)) is { } message
                        ? Results.Ok(message) : Results.NotFound())
            .WithTags("conversations")
            .RequireAuthorization(Permissions.ChatSendMessage)
            .Produces<ConversationMessageDto>()
            .WithSummary("Sürücüye mesaj gönder (konuşma yoksa açılır)");
    }

    public sealed record MessageBody(
        string Body, ChatAuthor Author = ChatAuthor.Operations, Guid? OrderId = null,
        Guid? AttachmentFileId = null, double? Latitude = null, double? Longitude = null);
}
