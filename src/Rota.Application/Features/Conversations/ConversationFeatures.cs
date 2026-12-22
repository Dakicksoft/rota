using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Conversations;

public sealed record ConversationDto(
    Guid Id, string PublicId, Guid DriverId, string? DriverName, Guid? OrderId,
    string? Subject, DateTime? LastMessageAt, string? LastMessagePreview,
    int UnreadByOperations, int UnreadByDriver, bool IsClosed, DateTime? Created);

public sealed record ConversationMessageDto(
    Guid Id, Guid ConversationId, ChatAuthor Author, string AuthorLabel,
    Guid? AuthorUserId, Guid? OrderId, string Body, Guid? AttachmentFileId,
    double? Latitude, double? Longitude, DateTime SentAt);

// ── Konuşmalar ───────────────────────────────────────────────────────────────
public sealed record GetConversationsQuery(Guid? DriverId = null, bool OpenOnly = true)
    : IRequest<IReadOnlyList<ConversationDto>>;

internal sealed class GetConversationsHandler(IApplicationDbContext db)
    : IRequestHandler<GetConversationsQuery, IReadOnlyList<ConversationDto>>
{
    public async ValueTask<IReadOnlyList<ConversationDto>> Handle(
        GetConversationsQuery request, CancellationToken cancellationToken)
    {
        var query = db.Conversations.AsNoTracking();
        if (request.DriverId is { } driverId) query = query.Where(c => c.DriverId == driverId);
        if (request.OpenOnly) query = query.Where(c => !c.IsClosed);

        var conversations = await query
            // Cevap bekleyen üstte: okunmamış mesajı olan konuşma sıranın başına gelmeli.
            .OrderByDescending(c => c.UnreadByOperations > 0)
            .ThenByDescending(c => c.LastMessageAt ?? c.Created)
            .ToListAsync(cancellationToken);

        var driverIds = conversations.Select(c => c.DriverId).Distinct().ToList();
        var drivers = await db.Drivers.AsNoTracking()
            .Where(d => driverIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.Name, cancellationToken);

        return conversations.Select(c => new ConversationDto(
            c.Id, c.PublicId, c.DriverId, drivers.GetValueOrDefault(c.DriverId),
            c.OrderId, c.Subject, c.LastMessageAt, c.LastMessagePreview,
            c.UnreadByOperations, c.UnreadByDriver, c.IsClosed, c.Created)).ToList();
    }
}

public sealed record GetConversationMessagesQuery(Guid ConversationId, int Limit = 100)
    : IRequest<IReadOnlyList<ConversationMessageDto>>;

internal sealed class GetConversationMessagesHandler(IApplicationDbContext db)
    : IRequestHandler<GetConversationMessagesQuery, IReadOnlyList<ConversationMessageDto>>
{
    public async ValueTask<IReadOnlyList<ConversationMessageDto>> Handle(
        GetConversationMessagesQuery request, CancellationToken cancellationToken)
    {
        // Son N mesaj alınır ama ekranda eskiden yeniye görünmeli.
        var messages = await db.ConversationMessages.AsNoTracking()
            .Where(m => m.ConversationId == request.ConversationId)
            .OrderByDescending(m => m.SentAt)
            .Take(Math.Clamp(request.Limit, 1, 500))
            .ToListAsync(cancellationToken);

        return messages
            .OrderBy(m => m.SentAt)
            .Select(m => new ConversationMessageDto(
                m.Id, m.ConversationId, m.Author, ConversationMessage.Label(m.Author),
                m.AuthorUserId, m.OrderId, m.Body, m.AttachmentFileId,
                m.Latitude, m.Longitude, m.SentAt))
            .ToList();
    }
}

/// <summary>
/// Sürücüye mesaj gönderir; konuşma yoksa açılır.
///
/// <para>Sürücü başına tek konuşma: her sipariş için ayrı sohbet açmak sürücünün
/// ekranını onlarca konuşmayla doldurur. Sipariş bağlamı mesajda taşınır.</para>
/// </summary>
public sealed record SendChatMessageCommand(
    Guid DriverId, string Body, ChatAuthor Author = ChatAuthor.Operations,
    Guid? OrderId = null, Guid? AttachmentFileId = null,
    double? Latitude = null, double? Longitude = null) : IRequest<ConversationMessageDto?>;

internal sealed class SendChatMessageHandler(
    IApplicationDbContext db, IDateTime dateTime, ICurrentUserAccessor currentUser,
    IRealtimeNotifier realtime, ILogger<SendChatMessageHandler> logger)
    : IRequestHandler<SendChatMessageCommand, ConversationMessageDto?>
{
    public async ValueTask<ConversationMessageDto?> Handle(
        SendChatMessageCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Body)) return null;

        var driver = await db.Drivers.AsNoTracking()
            .Where(d => d.Id == request.DriverId)
            .Select(d => new { d.Id, d.CompanyId })
            .FirstOrDefaultAsync(cancellationToken);

        if (driver is null) return null;

        var conversation = await db.Conversations
            .FirstOrDefaultAsync(c => c.DriverId == request.DriverId, cancellationToken);

        if (conversation is null)
        {
            conversation = Conversation.Create(request.DriverId, request.OrderId);
            conversation.CompanyId = driver.CompanyId;
            db.Conversations.Add(conversation);
        }

        var now = dateTime.Now;

        var message = ConversationMessage.Create(
            conversation.Id, request.Author, request.Body, now,
            request.Author == ChatAuthor.Operations ? currentUser.UserId : null,
            request.OrderId, request.AttachmentFileId, request.Latitude, request.Longitude);

        message.CompanyId = driver.CompanyId;
        db.ConversationMessages.Add(message);

        conversation.RegisterMessage(request.Author, request.Body, now);
        await db.SaveChangesAsync(cancellationToken);

        // Canlı yayın mesajın kaydedilmesini engellemez: bağlantı yoksa mesaj yine durur.
        try
        {
            await realtime.ChatMessageReceivedAsync(driver.CompanyId, new ChatMessageEvent(
                conversation.Id, message.Id, driver.Id, ConversationMessage.Label(request.Author),
                message.Body, message.OrderId, message.SentAt), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sohbet mesajı yayınlanamadı ({Conversation})", conversation.PublicId);
        }

        return new ConversationMessageDto(
            message.Id, message.ConversationId, message.Author,
            ConversationMessage.Label(message.Author), message.AuthorUserId, message.OrderId,
            message.Body, message.AttachmentFileId, message.Latitude, message.Longitude,
            message.SentAt);
    }
}

public sealed record MarkConversationReadCommand(Guid ConversationId, ChatAuthor Reader)
    : IRequest<bool>;

internal sealed class MarkConversationReadHandler(IApplicationDbContext db)
    : IRequestHandler<MarkConversationReadCommand, bool>
{
    public async ValueTask<bool> Handle(
        MarkConversationReadCommand request, CancellationToken cancellationToken)
    {
        var conversation = await db.Conversations
            .FirstOrDefaultAsync(c => c.Id == request.ConversationId, cancellationToken);

        if (conversation is null) return false;

        conversation.MarkReadBy(request.Reader);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record SetConversationClosedCommand(Guid ConversationId, bool Closed) : IRequest<bool>;

internal sealed class SetConversationClosedHandler(IApplicationDbContext db)
    : IRequestHandler<SetConversationClosedCommand, bool>
{
    public async ValueTask<bool> Handle(
        SetConversationClosedCommand request, CancellationToken cancellationToken)
    {
        var conversation = await db.Conversations
            .FirstOrDefaultAsync(c => c.Id == request.ConversationId, cancellationToken);

        if (conversation is null) return false;

        if (request.Closed) conversation.Close();
        else conversation.Reopen();

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

/// <summary>Panel rozetinin sayısı: cevap bekleyen konuşma sayısı.</summary>
public sealed record GetUnreadConversationCountQuery : IRequest<int>;

internal sealed class GetUnreadConversationCountHandler(IApplicationDbContext db)
    : IRequestHandler<GetUnreadConversationCountQuery, int>
{
    public async ValueTask<int> Handle(
        GetUnreadConversationCountQuery request, CancellationToken cancellationToken) =>
        await db.Conversations.AsNoTracking()
            .CountAsync(c => !c.IsClosed && c.UnreadByOperations > 0, cancellationToken);
}
