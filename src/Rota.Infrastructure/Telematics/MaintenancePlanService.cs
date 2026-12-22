using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Telematics;

/// <summary>
/// Km ve süre bazlı periyodik bakım planı.
///
/// <para>Güncel kilometre yakıt kayıtlarındaki sayaç değerinden okunuyor: veri zaten
/// toplanıyordu, kullanılmıyordu. Sayaç okunamıyorsa plan yalnızca süre ölçütüyle
/// çalışır — km ölçütünü sıfır kilometreye göre değerlendirmek her aracı sürekli
/// "vadesi geçmiş" gösterirdi.</para>
/// </summary>
public sealed class MaintenancePlanService(
    IApplicationDbContext db, ICurrentUserAccessor currentUser, IDateTime dateTime)
    : IMaintenancePlanService
{
    public async Task<MaintenancePlan> CreateAsync(
        Guid vehicleId, string name, int intervalKm = 0, int intervalDays = 0,
        int lastServiceKm = 0, DateOnly? lastServiceOn = null, CancellationToken ct = default)
    {
        var plan = MaintenancePlan.Create(
            vehicleId, name, intervalKm, intervalDays, lastServiceKm,
            lastServiceOn ?? DateOnly.FromDateTime(dateTime.Now));

        plan.CompanyId = currentUser.CompanyId ?? Guid.Empty;

        db.MaintenancePlans.Add(plan);
        await db.SaveChangesAsync(ct);

        return plan;
    }

    public async Task<IReadOnlyList<MaintenancePlan>> ListAsync(
        Guid? vehicleId = null, CancellationToken ct = default)
    {
        var query = db.MaintenancePlans.AsNoTracking();
        if (vehicleId is { } id) query = query.Where(p => p.VehicleId == id);

        return await query.OrderBy(p => p.Name).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<MaintenanceDueItem>> DueAsync(CancellationToken ct = default)
    {
        var plans = await db.MaintenancePlans.AsNoTracking()
            .Where(p => p.IsActive)
            .ToListAsync(ct);

        if (plans.Count == 0) return [];

        var vehicleIds = plans.Select(p => p.VehicleId).Distinct().ToList();

        var plates = await db.Vehicles.AsNoTracking()
            .Where(v => vehicleIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.PlateNumber ?? v.Name, ct);

        var odometers = await CurrentOdometersAsync(vehicleIds, ct);
        var today = DateOnly.FromDateTime(dateTime.Now);

        var items = new List<MaintenanceDueItem>();

        foreach (var plan in plans)
        {
            var currentKm = odometers.GetValueOrDefault(plan.VehicleId);
            var due = plan.Evaluate(currentKm, today);

            if (due == MaintenanceDue.NotDue) continue;

            // Sayaç okunamayan araçta km kalanı bildirmek yanıltıcı olurdu.
            var kmRemaining = plan.DueAtKm is { } dueKm && currentKm > 0
                ? dueKm - currentKm
                : (int?)null;

            var daysRemaining = plan.DueOn is { } dueOn ? dueOn.DayNumber - today.DayNumber : (int?)null;

            items.Add(new MaintenanceDueItem(
                plan.Id, plan.VehicleId, plates.GetValueOrDefault(plan.VehicleId, "—"),
                plan.Name, due.ToString(), kmRemaining, daysRemaining, plan.DueAtKm, plan.DueOn));
        }

        // Vadesi geçmiş önce, sonra en yakın olan.
        return items
            .OrderByDescending(i => i.Due == nameof(MaintenanceDue.Overdue))
            .ThenBy(i => i.DaysRemaining ?? int.MaxValue)
            .ThenBy(i => i.KmRemaining ?? int.MaxValue)
            .ToList();
    }

    public async Task<bool> RecordServiceAsync(
        Guid planId, int atKm, DateOnly? on = null, CancellationToken ct = default)
    {
        var plan = await db.MaintenancePlans.FirstOrDefaultAsync(p => p.Id == planId, ct);
        if (plan is null) return false;

        plan.RecordService(atKm, on ?? DateOnly.FromDateTime(dateTime.Now));
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Araçların güncel sayaç değeri. Yakıt kaydındaki en yüksek sayaç esas alınır:
    /// kilometre geri gitmez, tek bir yanlış girilen düşük değer planı bozmamalı.
    /// </summary>
    private async Task<Dictionary<Guid, int>> CurrentOdometersAsync(
        List<Guid> vehicleIds, CancellationToken ct) =>
        await db.FuelReports.AsNoTracking()
            .Where(f => f.VehicleId != null && vehicleIds.Contains(f.VehicleId.Value)
                        && f.Odometer != null)
            .GroupBy(f => f.VehicleId!.Value)
            .Select(g => new { VehicleId = g.Key, Odometer = g.Max(x => x.Odometer!.Value) })
            .ToDictionaryAsync(x => x.VehicleId, x => (int)x.Odometer, ct);
}
