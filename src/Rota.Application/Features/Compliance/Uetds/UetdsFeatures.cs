using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Compliance.Uetds;

public sealed record UetdsNotificationDto(
    Guid Id, string PublicId, Guid ManifestId, string? ManifestNumber,
    string Status, string StatusLabel, long? SeferReferansNo, string? TakipNo,
    string? PlateNumber, string? TrailerPlate, string? DriverName,
    int LoadCount, decimal TotalWeightKg,
    DateTime? DepartureAt, DateTime? SentAt, DateTime? ConfirmedAt,
    int Attempts, DateTime? NextAttemptAt, string? Error,
    IReadOnlyList<string> Missing, bool IsLate);

/// <summary>Bildirim panosu — kaç sefer bildirilmedi sorusu tek bakışta cevaplanmalı.</summary>
public sealed record UetdsBoardDto(
    int Total, int Pending, int Confirmed, int Failed, int Late,
    IReadOnlyList<UetdsNotificationDto> Notifications);

// ── Liste ────────────────────────────────────────────────────────────────────

public sealed record GetUetdsNotificationsQuery(UetdsBildirimDurumu? Status = null, int Take = 200)
    : IRequest<UetdsBoardDto>;

internal sealed class GetUetdsNotificationsHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetUetdsNotificationsQuery, UetdsBoardDto>
{
    public async ValueTask<UetdsBoardDto> Handle(
        GetUetdsNotificationsQuery request, CancellationToken cancellationToken)
    {
        var query = db.UetdsNotifications.AsNoTracking();
        if (request.Status is { } status) query = query.Where(n => n.Status == status);

        var rows = await query
            .OrderByDescending(n => n.DepartureAt ?? n.Created)
            .Take(Math.Clamp(request.Take, 1, 500))
            .ToListAsync(cancellationToken);

        var manifestIds = rows.Select(n => n.ManifestId).Distinct().ToList();

        var manifests = await db.Manifests.AsNoTracking()
            .Where(m => manifestIds.Contains(m.Id))
            .Select(m => new { m.Id, Number = m.InternalId ?? m.PublicId })
            .ToDictionaryAsync(m => m.Id, m => m.Number, cancellationToken);

        var now = dateTime.Now;
        var items = rows.Select(n => Map(n, manifests.GetValueOrDefault(n.ManifestId), now)).ToList();

        return new UetdsBoardDto(
            items.Count,
            items.Count(i => i.Status is "Kuyrukta" or "Gonderildi" or "Taslak"),
            items.Count(i => i.Status == "Onaylandi"),
            items.Count(i => i.Status == "Basarisiz"),
            items.Count(i => i.IsLate && i.Status != "IptalEdildi"),
            items);
    }

    internal static UetdsNotificationDto Map(UetdsNotification n, string? manifestNumber, DateTime now) =>
        new(n.Id, n.PublicId, n.ManifestId, manifestNumber,
            n.Status.ToString(), UetdsNotification.Label(n.Status),
            n.SeferReferansNo, n.TakipNo, n.PlateNumber, n.TrailerPlate, n.DriverName,
            n.LoadCount, n.TotalWeightKg, n.DepartureAt, n.SentAt, n.ConfirmedAt,
            n.Attempts, n.NextAttemptAt, n.Error,
            n.ValidationErrors?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [],
            n.IsLate(now));
}

// ── Tek sefer ────────────────────────────────────────────────────────────────

public sealed record GetManifestUetdsQuery(Guid ManifestId) : IRequest<UetdsNotificationDto?>;

internal sealed class GetManifestUetdsHandler(
    IApplicationDbContext db, IUetdsService uetds, IDateTime dateTime)
    : IRequestHandler<GetManifestUetdsQuery, UetdsNotificationDto?>
{
    public async ValueTask<UetdsNotificationDto?> Handle(
        GetManifestUetdsQuery request, CancellationToken cancellationToken)
    {
        var notification = await uetds.GetAsync(request.ManifestId, cancellationToken);
        if (notification is null) return null;

        var number = await db.Manifests.AsNoTracking()
            .Where(m => m.Id == request.ManifestId)
            .Select(m => m.InternalId ?? m.PublicId)
            .FirstOrDefaultAsync(cancellationToken);

        return GetUetdsNotificationsHandler.Map(notification, number, dateTime.Now);
    }
}

/// <summary>Gönderim öncesi eksik denetimi — sefer ekranı hareket öncesinde bunu gösterir.</summary>
public sealed record PreviewUetdsQuery(Guid ManifestId) : IRequest<IReadOnlyList<string>>;

internal sealed class PreviewUetdsHandler(IUetdsService uetds)
    : IRequestHandler<PreviewUetdsQuery, IReadOnlyList<string>>
{
    public async ValueTask<IReadOnlyList<string>> Handle(
        PreviewUetdsQuery request, CancellationToken cancellationToken) =>
        (await uetds.PrepareAsync(request.ManifestId, cancellationToken)).Dogrulama.Eksikler;
}

// ── Komutlar ─────────────────────────────────────────────────────────────────

public sealed record QueueUetdsCommand(Guid ManifestId) : IRequest<UetdsResult>;

internal sealed class QueueUetdsHandler(IUetdsService uetds)
    : IRequestHandler<QueueUetdsCommand, UetdsResult>
{
    public async ValueTask<UetdsResult> Handle(
        QueueUetdsCommand request, CancellationToken cancellationToken) =>
        await uetds.QueueAsync(request.ManifestId, cancellationToken);
}

public sealed record RequeueUetdsCommand(Guid NotificationId) : IRequest<UetdsResult>;

internal sealed class RequeueUetdsHandler(IUetdsService uetds)
    : IRequestHandler<RequeueUetdsCommand, UetdsResult>
{
    public async ValueTask<UetdsResult> Handle(
        RequeueUetdsCommand request, CancellationToken cancellationToken) =>
        await uetds.RequeueAsync(request.NotificationId, cancellationToken);
}

public sealed record CancelUetdsCommand(Guid ManifestId, string? Reason = null) : IRequest<UetdsResult>;

internal sealed class CancelUetdsHandler(IUetdsService uetds)
    : IRequestHandler<CancelUetdsCommand, UetdsResult>
{
    public async ValueTask<UetdsResult> Handle(
        CancelUetdsCommand request, CancellationToken cancellationToken) =>
        await uetds.CancelAsync(request.ManifestId, request.Reason, cancellationToken);
}

/// <summary>Kuyruğu elle işlet — arka plan turunu beklemeden.</summary>
public sealed record ProcessUetdsQueueCommand(int Limit = 50) : IRequest<UetdsRunResult>;

internal sealed class ProcessUetdsQueueHandler(IUetdsService uetds)
    : IRequestHandler<ProcessUetdsQueueCommand, UetdsRunResult>
{
    public async ValueTask<UetdsRunResult> Handle(
        ProcessUetdsQueueCommand request, CancellationToken cancellationToken) =>
        await uetds.ProcessDueAsync(request.Limit, cancellationToken);
}
