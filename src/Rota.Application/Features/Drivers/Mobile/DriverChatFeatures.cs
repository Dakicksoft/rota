using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.Conversations;
using Rota.Domain.Entities;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Drivers.Mobile;

/// <summary>
/// Sürücünün kendi konuşması.
///
/// <para><b>Neden ayrı bir sorgu:</b> konsolun konuşma uçları konuşma kimliğiyle çalışıyor ve
/// sürücü kendi konuşmasının kimliğini bilmiyor. Kimliği isteyen bir uç, sürücüye başka bir
/// konuşmanın kimliğini deneme imkânı da verirdi — burada sürücü kimliği daima oturumdan
/// geliyor, istekten değil.</para>
///
/// <para>Sürücü başına tek konuşma var (bkz. <see cref="Conversation"/>), o yüzden liste
/// ekranına gerek yok: mobilde tek bir sohbet ekranı yetiyor.</para>
/// </summary>
/// <param name="ConversationId">Henüz hiç mesajlaşılmadıysa <c>null</c>.</param>
public sealed record DriverChatDto(
    Guid? ConversationId, bool IsClosed, int Unread, IReadOnlyList<ConversationMessageDto> Messages);

public sealed record GetDriverChatQuery(Guid DriverId, int Limit = 100) : IRequest<DriverChatDto>;

internal sealed class GetDriverChatHandler(IApplicationDbContext db)
    : IRequestHandler<GetDriverChatQuery, DriverChatDto>
{
    public async ValueTask<DriverChatDto> Handle(GetDriverChatQuery request, CancellationToken cancellationToken)
    {
        var conversation = await db.Conversations.AsNoTracking()
            .Where(c => c.DriverId == request.DriverId)
            .Select(c => new { c.Id, c.IsClosed, c.UnreadByDriver })
            .FirstOrDefaultAsync(cancellationToken);

        // Konuşma yoksa boş ekran dönüyor; burada açmıyoruz. Okumak bir konuşma başlatmamalı
        // — açılan boş konuşma, dispeçin panelinde cevap bekleyen bir satır gibi görünürdü.
        if (conversation is null) return new DriverChatDto(null, false, 0, []);

        // Son N mesaj alınıp ekranda eskiden yeniye gösteriliyor; tavan aşılırsa kesilmesi
        // gereken uç konuşmanın başı.
        var messages = await db.ConversationMessages.AsNoTracking()
            .Where(m => m.ConversationId == conversation.Id)
            .OrderByDescending(m => m.SentAt)
            .Take(Math.Clamp(request.Limit, 1, 200))
            .ToListAsync(cancellationToken);

        return new DriverChatDto(
            conversation.Id, conversation.IsClosed, conversation.UnreadByDriver,
            messages
                .OrderBy(m => m.SentAt)
                .Select(m => new ConversationMessageDto(
                    m.Id, m.ConversationId, m.Author, ConversationMessage.Label(m.Author),
                    m.AuthorUserId, m.OrderId, m.Body, m.AttachmentFileId,
                    m.Latitude, m.Longitude, m.SentAt))
                .ToList());
    }
}

/// <summary>Sürücünün okunmamış mesaj sayısı — görev listesindeki rozet için.</summary>
public sealed record GetDriverUnreadCountQuery(Guid DriverId) : IRequest<int>;

internal sealed class GetDriverUnreadCountHandler(IApplicationDbContext db)
    : IRequestHandler<GetDriverUnreadCountQuery, int>
{
    public async ValueTask<int> Handle(GetDriverUnreadCountQuery request, CancellationToken cancellationToken) =>
        await db.Conversations.AsNoTracking()
            .Where(c => c.DriverId == request.DriverId)
            .Select(c => c.UnreadByDriver)
            .FirstOrDefaultAsync(cancellationToken);
}

/// <summary>
/// Sürücü konuşmasını okundu işaretler.
///
/// <para>Konsoldaki karşılığından ayrı: o, konuşma kimliği ve okuyan tarafı istekten alıyor.
/// Burada ikisi de sabit — sürücü yalnızca kendi konuşmasını, yalnızca kendi adına okundu
/// işaretleyebiliyor.</para>
/// </summary>
public sealed record MarkDriverChatReadCommand(Guid DriverId) : IRequest<bool>;

internal sealed class MarkDriverChatReadHandler(IApplicationDbContext db)
    : IRequestHandler<MarkDriverChatReadCommand, bool>
{
    public async ValueTask<bool> Handle(MarkDriverChatReadCommand request, CancellationToken cancellationToken)
    {
        var conversation = await db.Conversations
            .FirstOrDefaultAsync(c => c.DriverId == request.DriverId, cancellationToken);

        if (conversation is null) return false;

        conversation.MarkReadBy(ChatAuthor.Driver);
        await db.SaveChangesAsync(cancellationToken);

        return true;
    }
}
