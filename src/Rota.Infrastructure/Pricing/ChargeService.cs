using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Pricing;

/// <summary>
/// Ek hizmet ücretleri ve yakıt farkı çözümlemesi.
///
/// <para><b>Yeniden hesaplama neden güvenli:</b> otomatik kalemler durak+tür bazında tekildir
/// (veritabanında filtreli tekil indeks) ve yalnızca <c>IsAutomatic</c> olanlar güncellenir.
/// Operatör bir kaleme dokunduğu anda kalem elle işaretlenir ve bir daha üzerine yazılmaz —
/// müzakere edilmiş bir bekleme ücreti gece çalışan bir işle sıfırlanmasın diye.</para>
/// </summary>
public sealed class ChargeService(
    IApplicationDbContext db,
    IDateTime dateTime,
    ILogger<ChargeService> logger) : IChargeService
{
    public async Task<ChargeCalculationResult> RecalculateDetentionAsync(
        Guid orderId, CancellationToken ct = default)
    {
        var notes = new List<string>();

        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.Id, o.CompanyId, o.PayloadId, o.CustomerId })
            .FirstOrDefaultAsync(ct);

        if (order is null) return new ChargeCalculationResult(0, 0, 0, ["Sipariş bulunamadı."]);

        var tariff = await ResolveTariffAsync(AccessorialType.Detention, order.CustomerId, ct);
        if (tariff is null)
            return new ChargeCalculationResult(0, 0, 0, ["Bekleme tarifesi tanımlı değil."]);

        var waypoints = await db.Waypoints
            .Where(w => w.PayloadId == order.PayloadId && w.ArrivedAt != null)
            .ToListAsync(ct);

        if (waypoints.Count == 0)
            return new ChargeCalculationResult(0, 0, 0, ["Varış kaydı olan durak yok."]);

        var existing = await db.OrderCharges
            .Where(c => c.OrderId == orderId && c.Type == AccessorialType.Detention && c.WaypointId != null)
            .ToListAsync(ct);

        var now = dateTime.Now;
        int created = 0, updated = 0;
        long total = 0;

        foreach (var waypoint in waypoints)
        {
            // Araç hâlâ duraktaysa süre "şu ana kadar" ölçülür; sefer bitince kesinleşir.
            if (waypoint.DwellTime(now) is not { } dwell) continue;

            var hours = (decimal)dwell.TotalHours;
            var billableHours = Math.Max(0, hours - tariff.FreeUnits);
            var current = existing.FirstOrDefault(c => c.WaypointId == waypoint.Id);

            if (billableHours <= 0)
            {
                // Ücretsiz sürenin içinde kaldı: daha önce üretilmiş otomatik kalem varsa
                // (süre sonradan düzeltilmiş olabilir) kaldırılır.
                if (current is { IsAutomatic: true, InvoiceId: null })
                {
                    db.OrderCharges.Remove(current);
                    updated++;
                }
                continue;
            }

            var amount = tariff.CalculateAmount(hours);

            if (current is null)
            {
                var charge = OrderCharge.FromTariff(
                    orderId, tariff, Math.Round(hours, 2), waypoint.Id, isAutomatic: true,
                    notes: $"{waypoint.Sequence}. durak — {dwell.TotalHours:0.##} saat bekleme "
                           + $"({tariff.FreeUnits:0.##} saat ücretsiz)");

                charge.CompanyId = order.CompanyId;
                db.OrderCharges.Add(charge);
                created++;
                total += amount;
            }
            else if (current is { IsAutomatic: true, InvoiceId: null })
            {
                current.UpdateAmount(Math.Round(hours, 2), tariff.UnitPrice, amount);
                updated++;
                total += amount;
            }
            else
            {
                // Elle düzenlenmiş ya da faturalanmış kaleme dokunulmaz.
                total += current.Amount;
                notes.Add($"{waypoint.Sequence}. durak kalemi elle düzenlenmiş, korundu.");
            }
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "Bekleme ücreti yeniden hesaplandı ({OrderId}): {Created} yeni, {Updated} güncel",
            orderId, created, updated);

        return new ChargeCalculationResult(created, updated, total, notes);
    }

    public async Task<Guid?> AddChargeAsync(
        Guid orderId, AccessorialType type, decimal quantity, long? unitPriceOverride = null,
        string? description = null, ChargeParty party = ChargeParty.Customer,
        Guid? waypointId = null, string? notes = null, CancellationToken ct = default)
    {
        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.Id, o.CompanyId, o.CustomerId })
            .FirstOrDefaultAsync(ct);

        if (order is null) return null;

        var tariff = await ResolveTariffAsync(type, order.CustomerId, ct);

        // Birim fiyat elle verilmişse tarifeyi ezer — pazarlıkla belirlenen tutar için gerekli.
        var unitPrice = unitPriceOverride ?? tariff?.UnitPrice ?? 0;
        var amount = unitPriceOverride is { } price
            ? (long)Math.Round(quantity * price, MidpointRounding.AwayFromZero)
            : tariff?.CalculateAmount(quantity) ?? 0;

        var charge = OrderCharge.Create(
            orderId, type, quantity, unitPrice, amount,
            tariff?.Unit, description ?? tariff?.Name, party, waypointId, tariff?.Id,
            isAutomatic: false, notes: notes);

        charge.CompanyId = order.CompanyId;
        db.OrderCharges.Add(charge);
        await db.SaveChangesAsync(ct);

        return charge.Id;
    }

    public async Task<decimal> ResolveFuelSurchargePercentAsync(
        Guid? customerId, CancellationToken ct = default)
    {
        // Müşteriye özel tarife genel tarifeden önce gelir.
        var schedule = await db.FuelSurchargeSchedules
            .Where(s => s.IsActive && (s.CustomerId == customerId || s.CustomerId == null))
            .OrderByDescending(s => s.CustomerId != null)
            .FirstOrDefaultAsync(ct);

        if (schedule is null) return 0m;

        var brackets = await db.FuelSurchargeBrackets
            .Where(b => b.ScheduleId == schedule.Id)
            .OrderBy(b => b.MinPrice)
            .ToListAsync(ct);

        return FuelSurchargeBracket.ResolvePercent(brackets, schedule.CurrentDieselPrice);
    }

    /// <summary>
    /// Tür için geçerli tarifeyi bulur: önce müşteriye özel, yoksa şirketin geneli.
    /// </summary>
    private async Task<AccessorialTariff?> ResolveTariffAsync(
        AccessorialType type, Guid? customerId, CancellationToken ct) =>
        await db.AccessorialTariffs
            .Where(t => t.IsActive && t.Type == type && (t.CustomerId == customerId || t.CustomerId == null))
            .OrderByDescending(t => t.CustomerId != null)
            .FirstOrDefaultAsync(ct);
}
