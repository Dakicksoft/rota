using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Delays;

public sealed record WaypointDelayDto(
    Guid Id, string PublicId, Guid WaypointId, Guid? OrderId, string? OrderPublicId,
    int Sequence, string? PlaceName,
    DateTime PlannedAt, DateTime ActualAt, int MinutesLate,
    DelayReason Reason, DelayFaultParty FaultParty, bool IsFaultConfirmed, bool IsDisputed,
    string? Description, DateTime DeterminedAt);

// ── Siparişin gecikmeleri ────────────────────────────────────────────────────
public sealed record GetOrderDelaysQuery(Guid OrderId) : IRequest<IReadOnlyList<WaypointDelayDto>>;

internal sealed class GetOrderDelaysHandler(IApplicationDbContext db)
    : IRequestHandler<GetOrderDelaysQuery, IReadOnlyList<WaypointDelayDto>>
{
    public async ValueTask<IReadOnlyList<WaypointDelayDto>> Handle(
        GetOrderDelaysQuery request, CancellationToken cancellationToken)
    {
        var delays = await db.WaypointDelays.AsNoTracking()
            .Where(d => d.OrderId == request.OrderId)
            .OrderBy(d => d.PlannedAt)
            .ToListAsync(cancellationToken);

        if (delays.Count == 0) return [];

        return await EnrichAsync(db, delays, cancellationToken);
    }

    /// <summary>Gecikmelere durak sırası, adres adı ve sipariş numarasını ekler.</summary>
    internal static async Task<List<WaypointDelayDto>> EnrichAsync(
        IApplicationDbContext db, List<WaypointDelay> delays, CancellationToken ct)
    {
        var waypointIds = delays.Select(d => d.WaypointId).ToList();
        var waypoints = await db.Waypoints.AsNoTracking()
            .Where(w => waypointIds.Contains(w.Id))
            .Select(w => new { w.Id, w.Sequence, w.PlaceId })
            .ToDictionaryAsync(w => w.Id, ct);

        var placeIds = waypoints.Values.Select(w => w.PlaceId).Distinct().ToList();
        var places = await db.Places.AsNoTracking()
            .Where(p => placeIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        var orderIds = delays.Where(d => d.OrderId != null).Select(d => d.OrderId!.Value).Distinct().ToList();
        var orders = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.PublicId, ct);

        return delays.Select(d =>
        {
            var waypoint = waypoints.GetValueOrDefault(d.WaypointId);
            return new WaypointDelayDto(
                d.Id, d.PublicId, d.WaypointId, d.OrderId,
                d.OrderId is { } oid ? orders.GetValueOrDefault(oid) : null,
                waypoint?.Sequence ?? 0,
                waypoint is null ? null : places.GetValueOrDefault(waypoint.PlaceId),
                d.PlannedAt, d.ActualAt, d.MinutesLate, d.Reason, d.FaultParty,
                d.IsFaultConfirmed, d.IsDisputed, d.Description, d.DeterminedAt);
        }).ToList();
    }
}

// ── Açık gecikmeler (sorumluluk atanmamış) ───────────────────────────────────
public sealed record GetOpenDelaysQuery(int Limit = 50) : IRequest<IReadOnlyList<WaypointDelayDto>>;

internal sealed class GetOpenDelaysHandler(IApplicationDbContext db)
    : IRequestHandler<GetOpenDelaysQuery, IReadOnlyList<WaypointDelayDto>>
{
    public async ValueTask<IReadOnlyList<WaypointDelayDto>> Handle(
        GetOpenDelaysQuery request, CancellationToken cancellationToken)
    {
        var delays = await db.WaypointDelays.AsNoTracking()
            .Where(d => !d.IsFaultConfirmed)
            .OrderByDescending(d => d.MinutesLate)
            .Take(Math.Clamp(request.Limit, 1, 200))
            .ToListAsync(cancellationToken);

        return delays.Count == 0
            ? []
            : await GetOrderDelaysHandler.EnrichAsync(db, delays, cancellationToken);
    }
}

// ── Değerlendir ──────────────────────────────────────────────────────────────
public sealed record EvaluateOrderDelaysCommand(Guid OrderId) : IRequest<DelayEvaluationResult>;

internal sealed class EvaluateOrderDelaysHandler(IDelayService delays)
    : IRequestHandler<EvaluateOrderDelaysCommand, DelayEvaluationResult>
{
    public async ValueTask<DelayEvaluationResult> Handle(
        EvaluateOrderDelaysCommand request, CancellationToken cancellationToken) =>
        await delays.EvaluateOrderAsync(request.OrderId, cancellationToken);
}

// ── Sorumluluk ata ───────────────────────────────────────────────────────────
public sealed record AssignDelayFaultCommand(
    Guid Id, DelayFaultParty? FaultParty, DelayReason? Reason = null, string? Description = null)
    : IRequest<bool>;

internal sealed class AssignDelayFaultHandler(IDelayService delays)
    : IRequestHandler<AssignDelayFaultCommand, bool>
{
    public async ValueTask<bool> Handle(AssignDelayFaultCommand request, CancellationToken cancellationToken) =>
        await delays.AssignFaultAsync(
            request.Id, request.FaultParty, request.Reason, request.Description, cancellationToken);
}

public sealed record SetDelayDisputedCommand(Guid Id, bool Disputed) : IRequest<bool>;

internal sealed class SetDelayDisputedHandler(IDelayService delays)
    : IRequestHandler<SetDelayDisputedCommand, bool>
{
    public async ValueTask<bool> Handle(SetDelayDisputedCommand request, CancellationToken cancellationToken) =>
        await delays.SetDisputedAsync(request.Id, request.Disputed, cancellationToken);
}

// ── Randevu ──────────────────────────────────────────────────────────────────
public sealed record SetWaypointAppointmentCommand(
    Guid WaypointId, AppointmentType Type, DateTime? From, DateTime? To,
    int FlexMinutes = 0, string? DockCode = null, string? Reference = null) : IRequest<bool>;

internal sealed class SetWaypointAppointmentHandler(IApplicationDbContext db)
    : IRequestHandler<SetWaypointAppointmentCommand, bool>
{
    public async ValueTask<bool> Handle(
        SetWaypointAppointmentCommand request, CancellationToken cancellationToken)
    {
        var waypoint = await db.Waypoints.FirstOrDefaultAsync(w => w.Id == request.WaypointId, cancellationToken);
        if (waypoint is null) return false;

        waypoint.SetAppointment(
            request.Type, request.From, request.To, request.FlexMinutes,
            request.DockCode, request.Reference);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

/// <summary>Durakta varış/ayrılış damgası — sürücü uygulaması ve operatör kullanır.</summary>
public sealed record MarkWaypointTimeCommand(Guid WaypointId, bool Departed, DateTime? At = null)
    : IRequest<bool>;

internal sealed class MarkWaypointTimeHandler(
    IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<MarkWaypointTimeCommand, bool>
{
    public async ValueTask<bool> Handle(MarkWaypointTimeCommand request, CancellationToken cancellationToken)
    {
        var waypoint = await db.Waypoints.FirstOrDefaultAsync(w => w.Id == request.WaypointId, cancellationToken);
        if (waypoint is null) return false;

        var at = request.At ?? dateTime.Now;
        if (request.Departed) waypoint.MarkDeparted(at);
        else waypoint.MarkArrived(at);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Performans ───────────────────────────────────────────────────────────────
public sealed record GetDelayStatisticsQuery(DateTime From, DateTime To, Guid? VendorId = null)
    : IRequest<DelayStatistics>;

internal sealed class GetDelayStatisticsHandler(IDelayService delays)
    : IRequestHandler<GetDelayStatisticsQuery, DelayStatistics>
{
    public async ValueTask<DelayStatistics> Handle(
        GetDelayStatisticsQuery request, CancellationToken cancellationToken) =>
        await delays.GetStatisticsAsync(request.From, request.To, request.VendorId, cancellationToken);
}
