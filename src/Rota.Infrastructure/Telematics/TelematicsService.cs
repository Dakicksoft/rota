using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Compliance;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Telematics;

/// <summary>
/// Telematik alım kanalı.
///
/// <para>Cihazlar bağlantı koptuğunda veriyi biriktirip topluca gönderir; uçlar bu yüzden
/// toplu kabul ediyor. Hatalı tek nokta turu durdurmuyor — kapsama dışından dönen aracın
/// yüz noktasını bir bozuk kayıt yüzünden düşürmek, iz kaybı demektir.</para>
///
/// <para>Kimlik plakayla kurulur: cihaz Rota'nın iç kimliklerini bilmez. Plaka
/// normalleştiriliyor, çünkü cihaz "34 ABC 123" de gönderebilir "34abc123" de.</para>
/// </summary>
public sealed class TelematicsService(
    IApplicationDbContext db, ICurrentUserAccessor currentUser, IDateTime dateTime,
    IRealtimeNotifier realtime)
    : ITelematicsService
{
    /// <summary>Tek çağrıda kabul edilen en fazla nokta; daha fazlası isteği bölünmeli.</summary>
    private const int MaxBatch = 1_000;

    public async Task<IngestResult> IngestPositionsAsync(
        IReadOnlyList<PositionPoint> points, CancellationToken ct = default)
    {
        if (points.Count == 0) return IngestResult.Empty;

        if (points.Count > MaxBatch)
            return new IngestResult(0, points.Count,
                [$"Tek çağrıda en fazla {MaxBatch} nokta gönderilebilir."]);

        var vehicles = await VehiclesByPlateAsync(points.Select(p => p.Plate), ct);

        var errors = new List<string>();
        var accepted = 0;

        // Konumu gerçekten ilerleyen araçlar; yayın kaydetmeden sonra tek seferde yapılıyor.
        var moved = new Dictionary<Guid, Vehicle>();

        foreach (var point in points)
        {
            var key = UetdsKurallari.Temizle(point.Plate ?? "");

            if (!vehicles.TryGetValue(key, out var vehicle))
            {
                errors.Add($"{point.Plate}: araç bulunamadı.");
                continue;
            }

            if (Math.Abs(point.Latitude) > 90 || Math.Abs(point.Longitude) > 180)
            {
                errors.Add($"{point.Plate}: koordinat aralık dışı.");
                continue;
            }

            db.Positions.Add(Position.Record(
                "vehicle", vehicle.Id, point.Longitude, point.Latitude, point.RecordedAt,
                heading: point.Heading, speed: point.Speed));

            // Araç kartındaki son konum yalnızca ileri gider: gecikmeli gelen eski nokta
            // canlı haritayı geriye çekmemeli.
            if (vehicle.LocationUpdatedAt is null || point.RecordedAt > vehicle.LocationUpdatedAt)
            {
                vehicle.UpdateLocation(
                    point.Longitude, point.Latitude, point.RecordedAt,
                    point.Heading, point.Speed);

                // Yayınlanacak araçlar biriktiriliyor, nokta başına gönderilmiyor: bin
                // noktalık bir yığın bin olay demekti ve haritanın gördüğü tek şey yine
                // her aracın son konumu olurdu. Sözlük, aynı aracın sonraki noktasında
                // kaydı tazeliyor.
                moved[vehicle.Id] = vehicle;
            }

            accepted++;
        }

        if (accepted > 0) await db.SaveChangesAsync(ct);

        await BroadcastAsync(moved.Values, ct);

        return new IngestResult(accepted, points.Count - accepted, errors);
    }

    public async Task<IngestResult> IngestTemperaturesAsync(
        IReadOnlyList<TemperaturePoint> points, CancellationToken ct = default)
    {
        if (points.Count == 0) return IngestResult.Empty;

        if (points.Count > MaxBatch)
            return new IngestResult(0, points.Count,
                [$"Tek çağrıda en fazla {MaxBatch} ölçüm gönderilebilir."]);

        var vehicles = await VehiclesByPlateAsync(points.Select(p => p.Plate), ct);
        var vehicleIds = vehicles.Values.Select(v => v.Id).ToList();

        // Ölçüm anında yürüyen sefer: sınırlar ve sefer bağı buradan gelir.
        var activeManifests = await db.Manifests.AsNoTracking()
            .Where(m => m.Status == "in_progress"
                        && (vehicleIds.Contains(m.VehicleId!.Value)
                            || vehicleIds.Contains(m.TrailerId!.Value)))
            .Select(m => new { m.Id, m.VehicleId, m.TrailerId })
            .ToListAsync(ct);

        var limits = await ManifestLimitsAsync(activeManifests.Select(m => m.Id).ToList(), ct);

        var errors = new List<string>();
        var accepted = 0;

        foreach (var point in points)
        {
            var key = UetdsKurallari.Temizle(point.Plate ?? "");

            if (!vehicles.TryGetValue(key, out var vehicle))
            {
                errors.Add($"{point.Plate}: araç bulunamadı.");
                continue;
            }

            var manifest = activeManifests.FirstOrDefault(
                m => m.VehicleId == vehicle.Id || m.TrailerId == vehicle.Id);

            var (min, max) = manifest is not null
                ? limits.GetValueOrDefault(manifest.Id, (null, null))
                : (null, null);

            db.TemperatureReadings.Add(TemperatureReading.Create(
                vehicle.Id, TemperatureReading.ToDeci(point.Celsius), point.RecordedAt,
                manifest?.Id, point.Compartment, "telematics", min, max));

            accepted++;
        }

        if (accepted > 0) await db.SaveChangesAsync(ct);

        return new IngestResult(accepted, points.Count - accepted, errors);
    }

    public async Task<IReadOnlyList<TemperatureReading>> ManifestReadingsAsync(
        Guid manifestId, CancellationToken ct = default) =>
        await db.TemperatureReadings.AsNoTracking()
            .Where(r => r.ManifestId == manifestId)
            .OrderBy(r => r.RecordedAt)
            .ToListAsync(ct);

    /// <summary>
    /// Konumu ilerleyen araçları canlı haritaya duyurur.
    ///
    /// <para>Kaydetmeden <b>sonra</b> yapılıyor: yayınlanan konum veritabanına yazılmış olmalı,
    /// yoksa haritayı gören dispeç ile listeyi yenileyen dispeç farklı şeyler görürdü.</para>
    ///
    /// <para>Şirket kimliği yoksa (makine şeması olmadan çağrılan bir yol) sessizce atlanıyor:
    /// hangi kiracıya yayınlanacağı bilinmeden gönderilen bir olay, en iyi ihtimalle hiç kimseye
    /// gider.</para>
    /// </summary>
    private async Task BroadcastAsync(IEnumerable<Vehicle> vehicles, CancellationToken ct)
    {
        if (currentUser.CompanyId is not { } companyId) return;

        foreach (var v in vehicles)
        {
            if (v.Location is null || v.LocationUpdatedAt is not { } at) continue;

            await realtime.VehicleLocationChangedAsync(companyId, new VehicleLocationEvent(
                v.Id, v.Location.X, v.Location.Y, v.Heading, v.Speed, at, v.Name, v.PlateNumber), ct);
        }
    }

    /// <summary>Plakadan araca; plaka normalleştirilerek eşleşir.</summary>
    private async Task<Dictionary<string, Vehicle>> VehiclesByPlateAsync(
        IEnumerable<string?> plates, CancellationToken ct)
    {
        var keys = plates
            .Select(p => UetdsKurallari.Temizle(p ?? ""))
            .Where(p => p.Length > 0)
            .ToHashSet();

        if (keys.Count == 0) return [];

        var candidates = await db.Vehicles
            .Where(v => v.PlateNumber != null)
            .ToListAsync(ct);

        return candidates
            .Select(v => (Key: UetdsKurallari.Temizle(v.PlateNumber!), Vehicle: v))
            .Where(x => keys.Contains(x.Key))
            .GroupBy(x => x.Key)
            .ToDictionary(g => g.Key, g => g.First().Vehicle);
    }

    /// <summary>Seferlerin sıcaklık sınırları — yüklerin en dar aralığı bağlayıcıdır.</summary>
    private async Task<Dictionary<Guid, (int? Min, int? Max)>> ManifestLimitsAsync(
        List<Guid> manifestIds, CancellationToken ct)
    {
        if (manifestIds.Count == 0) return [];

        var orders = await db.ManifestOrders.AsNoTracking()
            .Where(mo => manifestIds.Contains(mo.ManifestId))
            .Select(mo => new { mo.ManifestId, mo.OrderId })
            .ToListAsync(ct);

        if (orders.Count == 0) return [];

        var orderIds = orders.Select(o => o.OrderId).ToList();

        var payloads = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .Join(db.Payloads.AsNoTracking(), o => o.PayloadId, p => p.Id,
                (o, p) => new { OrderId = o.Id, p.MinTemperatureC, p.MaxTemperatureC })
            .ToListAsync(ct);

        var result = new Dictionary<Guid, (int? Min, int? Max)>();

        foreach (var group in orders.GroupBy(o => o.ManifestId))
        {
            var rows = payloads.Where(p => group.Any(g => g.OrderId == p.OrderId)).ToList();

            // Aynı seferde birden çok yük varsa en dar aralık geçerlidir: bir yükün
            // sınırını aşan sıcaklık, diğerine uygun olsa bile zinciri kırar.
            var min = rows.Where(r => r.MinTemperatureC is not null)
                .Select(r => TemperatureReading.ToDeci(r.MinTemperatureC!.Value))
                .DefaultIfEmpty()
                .Max();

            var max = rows.Where(r => r.MaxTemperatureC is not null)
                .Select(r => TemperatureReading.ToDeci(r.MaxTemperatureC!.Value))
                .DefaultIfEmpty()
                .Min();

            result[group.Key] = (
                rows.Any(r => r.MinTemperatureC is not null) ? min : null,
                rows.Any(r => r.MaxTemperatureC is not null) ? max : null);
        }

        return result;
    }
}
