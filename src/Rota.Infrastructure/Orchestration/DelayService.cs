using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Orchestration;

/// <summary>
/// Randevu gecikmelerinin tespiti ve sorumluluk kaydı.
///
/// <para><b>Operatör kararı korunur:</b> yeniden değerlendirme yalnızca süreyi günceller;
/// sorumluluk operatör tarafından onaylanmışsa (<c>IsFaultConfirmed</c>) o kayda dokunulmaz.
/// Müzakere edilmiş bir kusur ataması arka plan işiyle sıfırlanmamalı.</para>
/// </summary>
public sealed class DelayService(
    IApplicationDbContext db,
    IDateTime dateTime,
    ILogger<DelayService> logger) : IDelayService
{
    public async Task<DelayEvaluationResult> EvaluateOrderAsync(
        Guid orderId, CancellationToken ct = default)
    {
        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.Id, o.CompanyId, o.PayloadId })
            .FirstOrDefaultAsync(ct);

        if (order is null) return new DelayEvaluationResult(0, 0, 0, 0);

        var waypoints = await db.Waypoints
            .Where(w => w.PayloadId == order.PayloadId && w.ArrivedAt != null)
            .ToListAsync(ct);

        var waypointIds = waypoints.Select(w => w.Id).ToList();
        var existing = await db.WaypointDelays
            .Where(d => waypointIds.Contains(d.WaypointId))
            .ToListAsync(ct);

        var now = dateTime.Now;
        int created = 0, updated = 0, cleared = 0, totalMinutes = 0;

        foreach (var waypoint in waypoints)
        {
            var lateMinutes = waypoint.LateMinutes();
            var current = existing.FirstOrDefault(d => d.WaypointId == waypoint.Id);

            if (lateMinutes is not { } minutes)
            {
                // Gecikme kalmadı (varış damgası düzeltilmiş olabilir). Operatörün üzerinde
                // çalıştığı kayıt korunur — silinirse müzakere geçmişi kaybolur.
                if (current is { IsFaultConfirmed: false })
                {
                    db.WaypointDelays.Remove(current);
                    cleared++;
                }
                continue;
            }

            totalMinutes += minutes;
            var deadline = waypoint.AppointmentDeadline()!.Value;

            if (current is null)
            {
                var delay = WaypointDelay.Create(
                    waypoint.Id, deadline, waypoint.ArrivedAt!.Value, minutes, now, orderId);

                delay.CompanyId = order.CompanyId;
                db.WaypointDelays.Add(delay);
                created++;
            }
            else if (current.MinutesLate != minutes)
            {
                current.UpdateTiming(deadline, waypoint.ArrivedAt!.Value, minutes);
                updated++;
            }
        }

        await db.SaveChangesAsync(ct);

        if (created + updated + cleared > 0)
            logger.LogInformation(
                "Gecikme değerlendirmesi {OrderId}: {Created} yeni, {Updated} güncel, {Cleared} kapandı",
                orderId, created, updated, cleared);

        return new DelayEvaluationResult(created, updated, cleared, totalMinutes);
    }

    public async Task<bool> AssignFaultAsync(
        Guid delayId, DelayFaultParty? faultParty, DelayReason? reason = null,
        string? description = null, CancellationToken ct = default)
    {
        var delay = await db.WaypointDelays.FirstOrDefaultAsync(d => d.Id == delayId, ct);
        if (delay is null) return false;

        delay.AssignFault(faultParty, reason, description);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> SetDisputedAsync(Guid delayId, bool disputed, CancellationToken ct = default)
    {
        var delay = await db.WaypointDelays.FirstOrDefaultAsync(d => d.Id == delayId, ct);
        if (delay is null) return false;

        delay.SetDisputed(disputed);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<DelayStatistics> GetStatisticsAsync(
        DateTime from, DateTime to, Guid? vendorId = null, CancellationToken ct = default)
    {
        // Dönemdeki, randevusu olan ve varışı kaydedilmiş duraklar.
        var stopsQuery = db.Waypoints.AsNoTracking()
            .Where(w => w.ArrivedAt != null
                        && w.ArrivedAt >= from && w.ArrivedAt <= to
                        && w.AppointmentType != AppointmentType.None
                        && w.AppointmentType != AppointmentType.FirstComeFirstServed);

        if (vendorId is { } vendor)
        {
            // Taşıyıcı filtresi: durak → payload → sipariş → atanmış sürücü → tedarikçi.
            var payloadIds = db.Orders.AsNoTracking()
                .Where(o => o.DriverAssignedId != null
                            && db.Drivers.Any(d => d.Id == o.DriverAssignedId && d.VendorId == vendor))
                .Select(o => o.PayloadId);

            stopsQuery = stopsQuery.Where(w => payloadIds.Contains(w.PayloadId));
        }

        var stops = await stopsQuery
            .Select(w => new { w.Id, w.ArrivedAt, w.AppointmentType, w.TimeWindowStart, w.TimeWindowEnd, w.FlexMinutes })
            .ToListAsync(ct);

        if (stops.Count == 0)
            return new DelayStatistics(0, 0, 0, 0, 100, new Dictionary<DelayFaultParty, int>());

        var stopIds = stops.Select(s => s.Id).ToList();
        var delays = await db.WaypointDelays.AsNoTracking()
            .Where(d => stopIds.Contains(d.WaypointId))
            .Select(d => new { d.WaypointId, d.MinutesLate, d.FaultParty })
            .ToListAsync(ct);

        var lateStops = delays.Select(d => d.WaypointId).Distinct().Count();
        var onTime = stops.Count - lateStops;

        var byFault = delays
            .GroupBy(d => d.FaultParty)
            .ToDictionary(g => g.Key, g => g.Count());

        return new DelayStatistics(
            stops.Count, onTime, lateStops, delays.Sum(d => d.MinutesLate),
            Math.Round(onTime * 100.0 / stops.Count, 1), byFault);
    }
}
