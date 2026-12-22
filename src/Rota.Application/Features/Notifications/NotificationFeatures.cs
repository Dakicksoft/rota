using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Notifications;

public sealed record NotificationDto(
    Guid Id, string PublicId, NotificationEvent Event, NotificationChannel Channel,
    NotificationStatus Status, string Recipient, string? Subject, string Body,
    Guid? SourceId, string? SourceType, int Attempts,
    DateTime? SentAt, DateTime? ReadAt, string? Error, DateTime? Created);

public sealed record NotificationTemplateDto(
    Guid Id, string PublicId, NotificationEvent Event, NotificationChannel Channel,
    string? Subject, string Body, bool IsActive);

public sealed record NotificationPreferenceDto(
    NotificationEvent Event, bool EmailEnabled, bool SmsEnabled, bool PushEnabled, bool InAppEnabled,
    bool IsDefault);

// ── Bildirim listesi ─────────────────────────────────────────────────────────
/// <summary>Bildirimleri listeler.</summary>
/// <param name="Mine">
/// Yalnızca oturumdaki panel kullanıcısına adreslenmiş bildirimler. Çandaki rozet bunu
/// kullanır: bildirim merkezi bir denetim kaydıdır (şirketin müşteriye ne gönderdiği orada
/// durur) ama rozet kişiseldir — bir operatörün bildirimi diğerinin çanında görünmemeli.
/// Kullanıcı kimliği istekten <b>alınmaz</b>, oturumdan okunur.
/// </param>
public sealed record GetNotificationsQuery(
    int Page = 1, int PageSize = 20, NotificationChannel? Channel = null,
    NotificationStatus? Status = null, bool UnreadOnly = false, bool Mine = false)
    : IRequest<PaginatedResult<NotificationDto>>;

internal sealed class GetNotificationsHandler(IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<GetNotificationsQuery, PaginatedResult<NotificationDto>>
{
    public async ValueTask<PaginatedResult<NotificationDto>> Handle(
        GetNotificationsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Notifications.AsNoTracking();
        if (request.Channel is { } channel) query = query.Where(n => n.Channel == channel);
        if (request.Status is { } status) query = query.Where(n => n.Status == status);
        if (request.UnreadOnly) query = query.Where(n => n.ReadAt == null);

        if (request.Mine)
        {
            // Kimlik çözülemiyorsa kapalı tarafa düşülür: kullanıcısı belirsiz bir istekte
            // "hepsi" döndürmek, kişisel süzgeci sessizce şirket geneline çevirirdi.
            if (currentUser.UserId is not { } userId)
                return new PaginatedResult<NotificationDto>([], 0, page, size);

            query = query.Where(n => n.UserId == userId);
        }

        var ordered = query.OrderByDescending(n => n.Created);
        var total = await ordered.CountAsync(cancellationToken);

        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(n => new NotificationDto(
                n.Id, n.PublicId, n.Event, n.Channel, n.Status, n.Recipient, n.Subject, n.Body,
                n.SourceId, n.SourceType, n.Attempts, n.SentAt, n.ReadAt, n.Error, n.Created))
            .ToListAsync(cancellationToken);

        return new PaginatedResult<NotificationDto>(items, total, page, size);
    }
}

public sealed record MarkNotificationReadCommand(Guid Id) : IRequest<bool>;

internal sealed class MarkNotificationReadHandler(
    IApplicationDbContext db, IDateTime dateTime, ICurrentUserAccessor currentUser)
    : IRequestHandler<MarkNotificationReadCommand, bool>
{
    public async ValueTask<bool> Handle(MarkNotificationReadCommand request, CancellationToken cancellationToken)
    {
        var notification = await db.Notifications.FirstOrDefaultAsync(n => n.Id == request.Id, cancellationToken);
        if (notification is null) return false;

        // Bir kullanıcıya adreslenmiş bildirimi yalnızca o kullanıcı okuyabilir. Kişisel
        // bildirim geldiği andan itibaren "okundu" başkasının basabileceği bir düğme olamaz;
        // aksi hâlde bir operatör diğerinin çanını sessize alabilirdi. Sahibi olmayan
        // (müşteriye giden) kayıtlar denetim kaydıdır, onları herkes işaretleyebilir.
        if (notification.UserId is { } owner && owner != currentUser.UserId) return false;

        notification.MarkRead(dateTime.Now);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Elle gönderim ve yeniden deneme ──────────────────────────────────────────
public sealed record SendOrderNotificationCommand(Guid OrderId, NotificationEvent Event)
    : IRequest<NotificationResult>;

internal sealed class SendOrderNotificationHandler(INotificationService notifications)
    : IRequestHandler<SendOrderNotificationCommand, NotificationResult>
{
    public async ValueTask<NotificationResult> Handle(
        SendOrderNotificationCommand request, CancellationToken cancellationToken) =>
        await notifications.NotifyOrderAsync(request.OrderId, request.Event, cancellationToken);
}

public sealed record RetryNotificationsCommand(int Limit = 50) : IRequest<NotificationResult>;

internal sealed class RetryNotificationsHandler(INotificationService notifications)
    : IRequestHandler<RetryNotificationsCommand, NotificationResult>
{
    public async ValueTask<NotificationResult> Handle(
        RetryNotificationsCommand request, CancellationToken cancellationToken) =>
        await notifications.RetryPendingAsync(request.Limit, cancellationToken);
}

// ── Şablonlar ────────────────────────────────────────────────────────────────
public sealed record GetNotificationTemplatesQuery : IRequest<IReadOnlyList<NotificationTemplateDto>>;

internal sealed class GetNotificationTemplatesHandler(IApplicationDbContext db)
    : IRequestHandler<GetNotificationTemplatesQuery, IReadOnlyList<NotificationTemplateDto>>
{
    public async ValueTask<IReadOnlyList<NotificationTemplateDto>> Handle(
        GetNotificationTemplatesQuery request, CancellationToken cancellationToken) =>
        await db.NotificationTemplates.AsNoTracking()
            .OrderBy(t => t.Event).ThenBy(t => t.Channel)
            .Select(t => new NotificationTemplateDto(
                t.Id, t.PublicId, t.Event, t.Channel, t.Subject, t.Body, t.IsActive))
            .ToListAsync(cancellationToken);
}

public sealed record UpsertNotificationTemplateCommand(
    NotificationEvent Event, NotificationChannel Channel, string Body, string? Subject)
    : IRequest<Guid>;

internal sealed class UpsertNotificationTemplateHandler(IApplicationDbContext db)
    : IRequestHandler<UpsertNotificationTemplateCommand, Guid>
{
    public async ValueTask<Guid> Handle(
        UpsertNotificationTemplateCommand request, CancellationToken cancellationToken)
    {
        // Olay + kanal başına tek şablon: varsa güncellenir, yoksa oluşturulur.
        var existing = await db.NotificationTemplates
            .FirstOrDefaultAsync(t => t.Event == request.Event && t.Channel == request.Channel, cancellationToken);

        if (existing is not null)
        {
            existing.Update(request.Body, request.Subject);
            await db.SaveChangesAsync(cancellationToken);
            return existing.Id;
        }

        var template = NotificationTemplate.Create(request.Event, request.Channel, request.Body, request.Subject);
        db.NotificationTemplates.Add(template);
        await db.SaveChangesAsync(cancellationToken);
        return template.Id;
    }
}

// ── Tercihler ────────────────────────────────────────────────────────────────
public sealed record GetNotificationPreferencesQuery : IRequest<IReadOnlyList<NotificationPreferenceDto>>;

internal sealed class GetNotificationPreferencesHandler(IApplicationDbContext db)
    : IRequestHandler<GetNotificationPreferencesQuery, IReadOnlyList<NotificationPreferenceDto>>
{
    public async ValueTask<IReadOnlyList<NotificationPreferenceDto>> Handle(
        GetNotificationPreferencesQuery request, CancellationToken cancellationToken)
    {
        var saved = await db.NotificationPreferences.AsNoTracking()
            .ToDictionaryAsync(p => p.Event, cancellationToken);

        // Kaydı olmayan olaylar varsayılanlarıyla döner — ekranda hepsi görünsün.
        return Enum.GetValues<NotificationEvent>()
            .Select(e =>
            {
                if (saved.TryGetValue(e, out var preference))
                    return new NotificationPreferenceDto(
                        e, preference.EmailEnabled, preference.SmsEnabled,
                        preference.PushEnabled, preference.InAppEnabled, false);

                var (email, sms, push, inApp) = NotificationPreference.Defaults(e);
                return new NotificationPreferenceDto(e, email, sms, push, inApp, true);
            })
            .ToList();
    }
}

public sealed record UpdateNotificationPreferenceCommand(
    NotificationEvent Event, bool EmailEnabled, bool SmsEnabled, bool PushEnabled, bool InAppEnabled)
    : IRequest<bool>;

internal sealed class UpdateNotificationPreferenceHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateNotificationPreferenceCommand, bool>
{
    public async ValueTask<bool> Handle(
        UpdateNotificationPreferenceCommand request, CancellationToken cancellationToken)
    {
        var preference = await db.NotificationPreferences
            .FirstOrDefaultAsync(p => p.Event == request.Event, cancellationToken);

        if (preference is null)
        {
            preference = NotificationPreference.Create(
                request.Event, request.EmailEnabled, request.SmsEnabled,
                request.PushEnabled, request.InAppEnabled);

            db.NotificationPreferences.Add(preference);
        }
        else
        {
            preference.Update(
                request.EmailEnabled, request.SmsEnabled, request.PushEnabled, request.InAppEnabled);
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
