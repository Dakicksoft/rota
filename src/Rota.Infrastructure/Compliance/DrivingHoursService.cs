using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Compliance;
using Rota.Domain.Entities;
using Rota.Infrastructure.Configurations;

namespace Rota.Infrastructure.Compliance;

/// <summary>
/// Çalışma-dinlenme kayıtları ve değerlendirme. Kural mantığı
/// <see cref="DrivingHours"/> içinde; burası yalnızca kaydı yönetir.
/// </summary>
public sealed class DrivingHoursService(
    IApplicationDbContext db, IDateTime dateTime,
    IOptions<DrivingHoursSettings> settings)
    : IDrivingHoursService
{
    /// <summary>
    /// Değerlendirme penceresi. İki haftalık sınır için iki tam hafta yetmez: içinde
    /// bulunulan haftanın başından iki hafta geriye gidilir, üstüne pay bırakılır.
    /// </summary>
    private const int LookbackDays = 21;

    /// <summary>Haftalık kotanın başladığı saat dilimi; varsayılan UTC.</summary>
    private TimeSpan WeekOffset => TimeSpan.FromHours(settings.Value.WeekStartOffsetHours);

    public async Task<DrivingHoursStatus?> EvaluateAsync(
        Guid driverId, DateTime? asOf = null, CancellationToken ct = default)
    {
        var moment = asOf ?? dateTime.Now;

        var exists = await db.Drivers.AsNoTracking().AnyAsync(d => d.Id == driverId, ct);
        if (!exists) return null;

        var segments = await SegmentsAsync(driverId, moment, ct);
        return DrivingHours.Evaluate(driverId, segments, moment, WeekOffset);
    }

    public async Task<IReadOnlyList<DriverHoursSummary>> FleetAsync(
        DateTime? asOf = null, CancellationToken ct = default)
    {
        var moment = asOf ?? dateTime.Now;
        var from = moment.AddDays(-LookbackDays);

        var drivers = await db.Drivers.AsNoTracking()
            .Select(d => new { d.Id, d.Name })
            .ToListAsync(ct);

        if (drivers.Count == 0) return [];

        var driverIds = drivers.Select(d => d.Id).ToList();

        // Tek sorguda çekilir: sürücü başına sorgu filo büyüdükçe ekranı yavaşlatırdı.
        var records = await db.DutyRecords.AsNoTracking()
            .Where(r => driverIds.Contains(r.DriverId)
                        && r.StartedAt < moment
                        && (r.EndedAt == null || r.EndedAt > from))
            .ToListAsync(ct);

        var weekOffset = WeekOffset;

        return drivers
            .Select(driver =>
            {
                var own = records.Where(r => r.DriverId == driver.Id).ToList();

                return new DriverHoursSummary(
                    driver.Id, driver.Name,
                    DrivingHours.Evaluate(
                        driver.Id, own.Select(r => r.ToSegment(moment)).ToList(), moment, weekOffset),
                    own.OrderBy(r => r.StartedAt).LastOrDefault(r => r.IsOpen)?.Activity);
            })
            // Mola gerekenler ve süresi dolanlar başa: müdahale sırası budur.
            .OrderByDescending(s => s.Status.Violations.Count)
            .ThenByDescending(s => s.Status.BreakDue)
            .ThenBy(s => s.Status.MinutesUntilDailyLimit)
            .ToList();
    }

    public async Task<DutyRecord> StartActivityAsync(
        Guid driverId, DutyActivity activity, DateTime? at = null,
        DutySource source = DutySource.Driver, Guid? vehicleId = null,
        Guid? manifestId = null, CancellationToken ct = default)
    {
        var moment = at ?? dateTime.Now;

        var open = await OpenRecordsAsync(driverId, ct);

        // Süren faaliyet zaten aynıysa kayıt bölünmemeli. Bölünseydi 45 dakikalık mola
        // iki ayrı parçaya düşerdi; kural her parçaya tek tek baktığı için hiçbiri mola
        // sayılmaz ve sürücü molasını vermiş olduğu hâlde bloke görünürdü.
        if (open is [{ } current] && current.Activity == activity) return current;

        // İki faaliyet aynı anda süremez; yeni faaliyet öncekini kapatır.
        foreach (var record in open) record.Close(moment);

        var started = DutyRecord.Create(
            driverId, activity, moment, source: source, vehicleId: vehicleId,
            manifestId: manifestId);

        db.DutyRecords.Add(started);
        await db.SaveChangesAsync(ct);

        return started;
    }

    /// <summary>Sürücünün açık etkinlik kaydını kapatır.</summary>
    /// <param name="manifestId">
    /// Verilirse yalnızca o sefere bağlı kayıt kapanır. Sefer biterken sürücünün
    /// molası kapatılmamalı: mola seferden bağımsız sürüyor olabilir.
    /// </param>
    public async Task<bool> CloseActivityAsync(
        Guid driverId, DateTime? at = null, Guid? manifestId = null,
        CancellationToken ct = default)
    {
        var open = await OpenRecordsAsync(driverId, ct);

        if (manifestId is { } id)
            open = open.Where(r => r.ManifestId == id).ToList();

        var moment = at ?? dateTime.Now;

        var closed = open.Count(r => r.Close(moment));
        if (closed == 0) return false;

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<DutyRecord> RecordAsync(
        Guid driverId, DutyActivity activity, DateTime startedAt, DateTime endedAt,
        DutySource source = DutySource.Manual, string? notes = null,
        CancellationToken ct = default)
    {
        // Çakışan kayıt sürüşü çift saydırır: aynı saat iki kayıtta birden geçtiğinde
        // sürücü sınırı aşmış görünür, ya da tersine mola iki kez sayılıp gerçek ihlal
        // gizlenir. Elle girişte bu en kolay yapılan hata.
        var overlapping = await db.DutyRecords.AsNoTracking()
            .Where(r => r.DriverId == driverId
                        && r.StartedAt < endedAt
                        && (r.EndedAt == null || r.EndedAt > startedAt))
            .OrderBy(r => r.StartedAt)
            .FirstOrDefaultAsync(ct);

        if (overlapping is not null)
        {
            var end = overlapping.EndedAt?.ToString("dd.MM HH:mm") ?? "sürüyor";

            throw new InvalidOperationException(
                $"Girilen aralık mevcut kayıtla çakışıyor: "
                + $"{DrivingHours.Label(overlapping.Activity)} "
                + $"{overlapping.StartedAt:dd.MM HH:mm} – {end}.");
        }

        var record = DutyRecord.Create(driverId, activity, startedAt, endedAt, source, notes: notes);

        db.DutyRecords.Add(record);
        await db.SaveChangesAsync(ct);

        return record;
    }

    public async Task<IReadOnlyList<DutyRecord>> ListAsync(
        Guid driverId, DateTime from, DateTime to, CancellationToken ct = default) =>
        await db.DutyRecords.AsNoTracking()
            .Where(r => r.DriverId == driverId && r.StartedAt < to
                        && (r.EndedAt == null || r.EndedAt > from))
            .OrderBy(r => r.StartedAt)
            .ToListAsync(ct);

    private async Task<List<DutyRecord>> OpenRecordsAsync(Guid driverId, CancellationToken ct) =>
        await db.DutyRecords
            .Where(r => r.DriverId == driverId && r.EndedAt == null)
            .ToListAsync(ct);

    private async Task<IReadOnlyList<DutySegment>> SegmentsAsync(
        Guid driverId, DateTime moment, CancellationToken ct)
    {
        var from = moment.AddDays(-LookbackDays);

        var records = await db.DutyRecords.AsNoTracking()
            .Where(r => r.DriverId == driverId && r.StartedAt < moment
                        && (r.EndedAt == null || r.EndedAt > from))
            .OrderBy(r => r.StartedAt)
            .ToListAsync(ct);

        return records.Select(r => r.ToSegment(moment)).ToList();
    }
}
