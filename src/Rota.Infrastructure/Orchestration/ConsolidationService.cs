using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Manifests;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Infrastructure.Orchestration;

/// <summary>
/// Parsiyel konsolidasyon: siparişleri sefere toplar, ölçüleri kolilerden hesaplar ve
/// sefer maliyetini paylaştırır.
///
/// <para><b>Neden ölçüler donduruluyor:</b> maliyet dağılımı ağırlık/desi oranına dayanıyor.
/// Koli ölçüsü sefer başladıktan sonra düzeltilirse (yaygın), dondurulmamış bir modelde eski
/// faturaların dayanağı değişirdi. Bu yüzden değerler <see cref="ManifestOrder"/>'a kopyalanır.</para>
/// </summary>
public sealed class ConsolidationService(
    IApplicationDbContext db,
    ILogger<ConsolidationService> logger) : IConsolidationService
{
    public async Task<ConsolidationResult> AddOrderAsync(
        Guid manifestId, Guid orderId, bool createStops = true, CancellationToken ct = default)
    {
        var manifest = await db.Manifests.FirstOrDefaultAsync(m => m.Id == manifestId, ct);
        if (manifest is null) return ConsolidationResult.Fail("Sefer bulunamadı.");
        if (!manifest.AcceptsOrders)
            return ConsolidationResult.Fail("Tamamlanmış ya da iptal edilmiş sefere sipariş eklenemez.");

        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.Id, o.CompanyId, o.PayloadId, o.PublicId })
            .FirstOrDefaultAsync(ct);

        if (order is null) return ConsolidationResult.Fail("Sipariş bulunamadı.");

        if (await db.ManifestOrders.AnyAsync(mo => mo.ManifestId == manifestId && mo.OrderId == orderId, ct))
            return ConsolidationResult.Fail("Sipariş bu sefere zaten eklenmiş.");

        // Aynı sipariş iki sefere birden konamaz — yük fiziksel olarak tek araçta.
        var otherManifest = await db.ManifestOrders
            .Where(mo => mo.OrderId == orderId)
            .Join(db.Manifests.Where(m => m.Status != "cancelled"), mo => mo.ManifestId, m => m.Id,
                (mo, m) => m.PublicId)
            .FirstOrDefaultAsync(ct);

        if (otherManifest is not null)
            return ConsolidationResult.Fail($"Sipariş {otherManifest} seferinde taşınıyor.");

        var metrics = await MeasureAsync(order.PayloadId, ct);

        var link = ManifestOrder.Create(
            manifestId, orderId, await NextSequenceAsync(manifestId, ct),
            metrics.WeightKg, metrics.VolumeM3, metrics.Desi, metrics.StopCount);

        link.CompanyId = order.CompanyId;
        db.ManifestOrders.Add(link);

        var totals = await RefreshTotalsAsync(manifest, extra: metrics, ct);

        // Ticari bağla birlikte operasyonel rota da güncellenir: siparişin teslim durağı
        // rotanın sonuna eklenir, alım yeri seferde yoksa alım bloğuna girer. Aksi hâlde
        // sonradan eklenen sipariş sürücünün rotasında hiç görünmezdi. Eski (bu değişiklikten
        // önce optimizer'ın kurduğu) seferde durak ZATEN varsa ikinci kez üretilmez — o akış
        // yalnız ticari bağı tamamlar.
        if (createStops && !await db.ManifestStops.AnyAsync(
                s => s.ManifestId == manifestId && s.OrderId == orderId, ct))
            await AppendStopsForOrderAsync(manifest, order.Id, order.PayloadId, ct);

        // Rotaya giren sipariş artık bu sürücünün yükü: atanmadan kalsaydı Dispatch ve
        // "Yeni Sefer" listelerinde görünmeye devam eder, ikinci kez planlanabilirdi.
        if (createStops && manifest.DriverId is { } manifestDriver
            && await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId, ct) is { } trackedOrder)
            trackedOrder.Assign(manifestDriver, manifest.VehicleId);

        await db.SaveChangesAsync(ct);

        var warnings = await CheckCapacityAsync(manifest, ct);
        warnings.AddRange(await CheckEquipmentAsync(manifest, order.PayloadId, ct));

        logger.LogInformation("Sipariş {OrderId} sefere eklendi {ManifestId}", orderId, manifestId);

        return new ConsolidationResult(
            true, null, link.Id, totals.WeightKg, await CapacityPercentAsync(manifest, ct), warnings);
    }

    public async Task<bool> RemoveOrderAsync(Guid manifestId, Guid orderId, CancellationToken ct = default)
    {
        var manifest = await db.Manifests.FirstOrDefaultAsync(m => m.Id == manifestId, ct);
        if (manifest is null) return false;

        var link = await db.ManifestOrders
            .FirstOrDefaultAsync(mo => mo.ManifestId == manifestId && mo.OrderId == orderId, ct);

        if (link is null) return false;
        if (link.InvoiceId is not null)
            throw new InvalidOperationException("Maliyet payı faturalanmış sipariş seferden çıkarılamaz.");

        db.ManifestOrders.Remove(link);

        // Siparişin henüz uğranmamış durakları rotadan düşer; varılmış/tamamlanmış durak
        // geçmiş kayıttır, silinmez. Kalanlar yeniden numaralanır, bacaklar tazelenir.
        var pendingStops = await db.ManifestStops
            .Where(s => s.ManifestId == manifestId && s.OrderId == orderId && s.Status == "pending")
            .ToListAsync(ct);

        foreach (var stop in pendingStops) db.ManifestStops.Remove(stop);

        // Alım durakları siparişe değil yere bağlıdır (OrderId boş). Kaldırılan sipariş o alım
        // yerini kullanan son siparişse, bekleyen alım durağı da sahipsiz kalır — sürücü artık
        // yük almayacağı depoya yönlendirilmemeli.
        var remainingPickupPlaces = await db.ManifestOrders
            .Where(mo => mo.ManifestId == manifestId && mo.OrderId != orderId)
            .Join(db.Orders, mo => mo.OrderId, o => o.Id, (mo, o) => o.PayloadId)
            .Join(db.Payloads, payloadId => payloadId, p => p.Id, (payloadId, p) => p.PickupId)
            .Where(pickupId => pickupId != null)
            .Select(pickupId => pickupId!.Value)
            .Distinct()
            .ToListAsync(ct);

        var orphanPickups = await db.ManifestStops
            .Where(s => s.ManifestId == manifestId && s.StopType == "pickup" && s.Status == "pending"
                        && (s.PlaceId == null || !remainingPickupPlaces.Contains(s.PlaceId.Value)))
            .ToListAsync(ct);

        foreach (var stop in orphanPickups) db.ManifestStops.Remove(stop);

        // Rotadan çıkan sipariş serbest kalır: ataması bu seferin sürücüsüne aitse temizlenir
        // ki Dispatch ve "Yeni Sefer" listelerinde yeniden planlanabilsin.
        if (await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId, ct) is { } removedOrder
            && manifest.DriverId is { } assignedDriver
            && removedOrder.DriverAssignedId == assignedDriver)
        {
            removedOrder.Assign(null, null);

            if (await db.Drivers.FirstOrDefaultAsync(d => d.Id == assignedDriver, ct) is { } driver
                && driver.CurrentJobId == orderId)
                driver.AssignToJob(null);
        }

        await db.SaveChangesAsync(ct);

        // Toplamlar kalan siparişlerden yeniden hesaplanır.
        await RefreshTotalsAsync(manifest, extra: null, ct);
        await RecalculateStopLegsAsync(manifest, ct);
        await db.SaveChangesAsync(ct);

        return true;
    }

    /// <summary>
    /// Sonradan eklenen siparişin duraklarını rotaya işler: teslim durağı sona; alım yeri
    /// (konumu biliniyorsa ve seferde aynı alım durağı yoksa) alım bloğunun sonuna eklenir.
    /// Ardından tüm bacaklar ve sefer toplamları yeniden hesaplanır. SaveChanges çağırana aittir.
    /// </summary>
    private async Task AppendStopsForOrderAsync(
        Manifest manifest, Guid orderId, Guid payloadId, CancellationToken ct)
    {
        var payload = await db.Payloads.AsNoTracking()
            .Where(p => p.Id == payloadId)
            .Select(p => new { p.PickupId, p.DropoffId })
            .FirstOrDefaultAsync(ct);

        if (payload is null) return;

        var stops = await db.ManifestStops
            .Where(s => s.ManifestId == manifest.Id)
            .OrderBy(s => s.Sequence)
            .ToListAsync(ct);

        // Yalnız BEKLEYEN alım durağı aynı yeri karşılar: tamamlanmış alım geçmişte kaldı —
        // araç o depodan ayrıldıysa geç eklenen yük için yeniden uğramak gerekir.
        if (payload.PickupId is { } pickupId
            && stops.All(s => !(s.StopType == "pickup" && s.Status == "pending" && s.PlaceId == pickupId)))
        {
            var pickupHasLocation = await db.Places.AsNoTracking()
                .AnyAsync(pl => pl.Id == pickupId && pl.Location != null, ct);

            if (pickupHasLocation)
            {
                // Araya girilen yer: alım bloğunun VE uğranmış durakların sonrası — yoldaki
                // sefere eklenen alım, sürücünün geride bıraktığı durakların önüne yazılamaz.
                var insertIndex = Math.Max(
                    stops.FindLastIndex(s => s.StopType == "pickup"),
                    stops.FindLastIndex(s => s.Status != "pending")) + 1;

                var pickupStop = ManifestStop.Create(
                    manifest.Id, insertIndex + 1, placeId: pickupId, stopType: "pickup");
                stops.Insert(insertIndex, pickupStop);
                db.ManifestStops.Add(pickupStop);
            }
        }

        var dropoffStop = ManifestStop.Create(
            manifest.Id, stops.Count + 1, orderId: orderId, placeId: payload.DropoffId, stopType: "dropoff");
        stops.Add(dropoffStop);
        db.ManifestStops.Add(dropoffStop);

        await RecalculateLegsAsync(manifest, stops, ct);
    }

    /// <summary>Seferin mevcut duraklarını sıra bozmadan yeniden numaralar ve bacakları tazeler.</summary>
    private async Task RecalculateStopLegsAsync(Manifest manifest, CancellationToken ct)
    {
        var stops = await db.ManifestStops
            .Where(s => s.ManifestId == manifest.Id)
            .OrderBy(s => s.Sequence)
            .ToListAsync(ct);

        await RecalculateLegsAsync(manifest, stops, ct);
    }

    private async Task RecalculateLegsAsync(
        Manifest manifest, List<ManifestStop> orderedStops, CancellationToken ct)
    {
        var placeIds = orderedStops
            .Where(s => s.PlaceId is not null)
            .Select(s => s.PlaceId!.Value)
            .Distinct()
            .ToList();

        var locationByPlace = await db.Places.AsNoTracking()
            .Where(pl => placeIds.Contains(pl.Id) && pl.Location != null)
            .Select(pl => new { pl.Id, pl.Location!.X, pl.Location.Y })
            .ToDictionaryAsync(x => x.Id, x => (x.X, x.Y), ct);

        (double, double)? origin = null;
        if (manifest.DriverId is { } driverId)
        {
            var driverLocation = await db.Drivers.AsNoTracking()
                .Where(d => d.Id == driverId && d.Location != null)
                .Select(d => new { d.Location!.X, d.Location.Y })
                .FirstOrDefaultAsync(ct);

            if (driverLocation is not null) origin = (driverLocation.X, driverLocation.Y);
        }

        var (totalDistance, totalDuration) = ManifestRouting.RecalculateLegs(orderedStops, locationByPlace, origin);
        manifest.SetTotals(totalDistance, totalDuration, orderedStops.Count);
    }

    public async Task<IReadOnlyList<string>> LinkOrdersForCommitAsync(
        Manifest manifest, IReadOnlyList<Guid> orderIds, CancellationToken ct = default)
    {
        var warnings = new List<string>();

        var orders = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.CompanyId, o.PayloadId })
            .ToListAsync(ct);

        var payloadIds = orders.Select(o => o.PayloadId).Distinct().ToList();

        // Ölçüler toplu çekilir: sipariş başına ayrı MeasureAsync turu, 200 siparişlik bir
        // dispatch'te binlerce gidiş-dönüş demekti.
        var parcelsByPayload = (await db.Parcels.AsNoTracking()
                .Where(p => payloadIds.Contains(p.PayloadId))
                .Select(p => new
                {
                    p.PayloadId, p.Weight, p.WeightUnit, p.Length, p.Width, p.Height, p.DimensionsUnit,
                })
                .ToListAsync(ct))
            .GroupBy(p => p.PayloadId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var stopCountByPayload = await db.Waypoints.AsNoTracking()
            .Where(wp => payloadIds.Contains(wp.PayloadId))
            .GroupBy(wp => wp.PayloadId)
            .Select(g => new { PayloadId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.PayloadId, g => g.Count, ct);

        double totalWeight = 0, totalVolume = 0, totalChargeable = 0;
        var sequence = 1;
        var linked = 0;

        foreach (var orderId in orderIds)
        {
            var order = orders.FirstOrDefault(o => o.Id == orderId);
            if (order is null) continue;

            double weight = 0, volume = 0, desi = 0;
            foreach (var parcel in parcelsByPayload.GetValueOrDefault(order.PayloadId) ?? [])
            {
                weight += CargoUnits.ToKilograms(parcel.Weight ?? 0, parcel.WeightUnit);

                if (parcel.Length is { } l && parcel.Width is { } w && parcel.Height is { } h)
                {
                    volume += CargoUnits.ToCubicMetres(l, w, h, parcel.DimensionsUnit);
                    desi += CargoUnits.Desi(l, w, h, parcel.DimensionsUnit);
                }
            }

            var link = ManifestOrder.Create(
                manifest.Id, orderId, sequence++, weight, volume, desi,
                stopCountByPayload.GetValueOrDefault(order.PayloadId));

            link.CompanyId = order.CompanyId;
            db.ManifestOrders.Add(link);
            linked++;

            totalWeight += weight;
            totalVolume += volume;
            totalChargeable += CargoUnits.ChargeableWeight(weight, desi);
        }

        manifest.SetLoadTotals(totalWeight, totalVolume, totalChargeable, linked);

        warnings.AddRange(await CheckCapacityAsync(manifest, ct));
        warnings.AddRange(await CheckEquipmentBulkAsync(manifest, payloadIds, ct));

        return warnings;
    }

    /// <summary>Birden çok yükün ekipman/soğuk zincir denetimi — araç bir kez okunur.</summary>
    private async Task<List<string>> CheckEquipmentBulkAsync(
        Manifest manifest, IReadOnlyList<Guid> payloadIds, CancellationToken ct)
    {
        var warnings = new List<string>();
        if (manifest.VehicleId is not { } vehicleId) return warnings;

        var payloads = await db.Payloads.AsNoTracking()
            .Where(p => payloadIds.Contains(p.Id))
            .Select(p => new EquipmentNeed(
                p.RequiredEquipment, p.TemperatureRegime, p.MinTemperatureC, p.MaxTemperatureC))
            .ToListAsync(ct);

        if (payloads.All(p => p.RequiredEquipment is null && p.TemperatureRegime == TemperatureRegime.Ambient))
            return warnings;

        var vehicle = await db.Vehicles.AsNoTracking()
            .Where(v => v.Id == vehicleId)
            .Select(v => new VehicleFit(v.PlateNumber, v.Equipment, v.MinTemperatureC, v.MaxTemperatureC))
            .FirstOrDefaultAsync(ct);

        if (vehicle is null) return warnings;

        foreach (var need in payloads)
            warnings.AddRange(EquipmentWarningsFor(vehicle, need));

        return warnings.Distinct().ToList();
    }

    private sealed record EquipmentNeed(
        EquipmentType? RequiredEquipment, TemperatureRegime TemperatureRegime,
        decimal? MinTemperatureC, decimal? MaxTemperatureC);

    private sealed record VehicleFit(
        string? PlateNumber, EquipmentType? Equipment, decimal? MinTemperatureC, decimal? MaxTemperatureC);

    /// <summary>Tek yükün ekipman/soğuk zincir uyarıları — tekil ve toplu denetim aynı kuralları kullanır.</summary>
    private static List<string> EquipmentWarningsFor(VehicleFit vehicle, EquipmentNeed need)
    {
        var warnings = new List<string>();
        var plate = vehicle.PlateNumber ?? "araç";
        var needsCooling = need.TemperatureRegime != TemperatureRegime.Ambient;

        if (need.RequiredEquipment is { } required)
        {
            if (vehicle.Equipment is not { } available)
                warnings.Add($"{plate} için ekipman tanımlı değil; yük "
                             + $"{EquipmentCompatibility.LabelFor(required)} istiyor.");
            else if (!EquipmentCompatibility.CanSubstitute(required, available))
                warnings.Add($"Ekipman uyumsuz: yük {EquipmentCompatibility.LabelFor(required)} istiyor, "
                             + $"{plate} {EquipmentCompatibility.LabelFor(available)}.");
        }

        if (needsCooling)
        {
            var (defaultMin, defaultMax) = EquipmentCompatibility.RangeFor(need.TemperatureRegime);
            var requiredMin = need.MinTemperatureC ?? defaultMin;
            var requiredMax = need.MaxTemperatureC ?? defaultMax;

            if (vehicle.Equipment is not EquipmentType.Reefer)
                warnings.Add($"Soğuk zincir gerekiyor ({EquipmentCompatibility.LabelFor(need.TemperatureRegime)}) "
                             + $"ama {plate} frigorifik değil.");
            else if (!EquipmentCompatibility.CoversTemperature(
                         vehicle.MinTemperatureC, vehicle.MaxTemperatureC, requiredMin, requiredMax))
                warnings.Add($"{plate} soğutma aralığı yetersiz: yük {requiredMin:0.#}/{requiredMax:0.#} °C "
                             + $"istiyor, araç {vehicle.MinTemperatureC:0.#}/{vehicle.MaxTemperatureC:0.#} °C.");
        }

        return warnings;
    }

    public async Task<AllocationSummary?> AllocateCostAsync(Guid manifestId, CancellationToken ct = default)
    {
        var manifest = await db.Manifests.FirstOrDefaultAsync(m => m.Id == manifestId, ct);
        if (manifest is null) return null;

        var links = await db.ManifestOrders
            .Where(mo => mo.ManifestId == manifestId)
            .OrderBy(mo => mo.Sequence)
            .ToListAsync(ct);

        if (links.Count == 0) return new AllocationSummary(manifest.LinehaulCost, manifest.AllocationBasis, []);

        // Faturalanmış paylar sabittir; yalnızca kalan tutar kalan siparişlere dağıtılır.
        var invoiced = links.Where(l => l.InvoiceId is not null).ToList();
        var open = links.Where(l => l.InvoiceId is null).ToList();
        var remaining = Math.Max(0, manifest.LinehaulCost - invoiced.Sum(l => l.CostShare));

        var allocations = CostAllocator.Allocate(open, remaining, manifest.AllocationBasis);

        foreach (var allocation in allocations)
        {
            var link = open.First(l => l.Id == allocation.ManifestOrderId);
            link.SetShare(allocation.Amount, allocation.Percent);
        }

        await db.SaveChangesAsync(ct);

        return await BuildSummaryAsync(manifest.LinehaulCost, manifest.AllocationBasis, links, ct);
    }

    public async Task<AllocationSummary?> PreviewAllocationAsync(
        Guid manifestId, long? costOverride = null, CostAllocationBasis? basisOverride = null,
        CancellationToken ct = default)
    {
        var manifest = await db.Manifests.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == manifestId, ct);

        if (manifest is null) return null;

        var links = await db.ManifestOrders.AsNoTracking()
            .Where(mo => mo.ManifestId == manifestId)
            .OrderBy(mo => mo.Sequence)
            .ToListAsync(ct);

        var cost = costOverride ?? manifest.LinehaulCost;
        var basis = basisOverride ?? manifest.AllocationBasis;

        var invoiced = links.Where(l => l.InvoiceId is not null).ToList();
        var open = links.Where(l => l.InvoiceId is null).ToList();
        var remaining = Math.Max(0, cost - invoiced.Sum(l => l.CostShare));

        var allocations = CostAllocator.Allocate(open, remaining, basis);

        // Önizlemede kayıt yok: hesaplanan tutarlar doğrudan özete yazılır.
        var byId = allocations.ToDictionary(a => a.ManifestOrderId);
        var orderIds = links.Select(l => l.OrderId).ToList();
        var publicIds = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.PublicId, ct);

        var lines = links.Select(l => new AllocationLine(
            l.OrderId,
            publicIds.GetValueOrDefault(l.OrderId, "—"),
            l.BasisValue(basis),
            byId.TryGetValue(l.Id, out var a) ? a.Amount : l.CostShare,
            byId.TryGetValue(l.Id, out var p) ? p.Percent : l.SharePercent,
            l.InvoiceId is not null)).ToList();

        return new AllocationSummary(cost, basis, lines);
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    private async Task<AllocationSummary> BuildSummaryAsync(
        long totalCost, CostAllocationBasis basis, List<ManifestOrder> links, CancellationToken ct)
    {
        var orderIds = links.Select(l => l.OrderId).ToList();
        var publicIds = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.PublicId, ct);

        return new AllocationSummary(totalCost, basis, links.Select(l => new AllocationLine(
            l.OrderId, publicIds.GetValueOrDefault(l.OrderId, "—"), l.BasisValue(basis),
            l.CostShare, l.SharePercent, l.InvoiceId is not null)).ToList());
    }

    private sealed record LoadMetrics(double WeightKg, double VolumeM3, double Desi, int StopCount);

    /// <summary>Siparişin kolilerinden ağırlık, hacim ve desi toplar; ölçüsüz koli sıfır sayılır.</summary>
    private async Task<LoadMetrics> MeasureAsync(Guid payloadId, CancellationToken ct)
    {
        var parcels = await db.Parcels.AsNoTracking()
            .Where(p => p.PayloadId == payloadId)
            .Select(p => new
            {
                p.Weight, p.WeightUnit, p.Length, p.Width, p.Height, p.DimensionsUnit,
            })
            .ToListAsync(ct);

        double weight = 0, volume = 0, desi = 0;

        foreach (var parcel in parcels)
        {
            weight += CargoUnits.ToKilograms(parcel.Weight ?? 0, parcel.WeightUnit);

            if (parcel.Length is { } l && parcel.Width is { } w && parcel.Height is { } h)
            {
                volume += CargoUnits.ToCubicMetres(l, w, h, parcel.DimensionsUnit);
                desi += CargoUnits.Desi(l, w, h, parcel.DimensionsUnit);
            }
        }

        var stopCount = await db.Waypoints.CountAsync(wp => wp.PayloadId == payloadId, ct);

        return new LoadMetrics(weight, volume, desi, stopCount);
    }

    private async Task<int> NextSequenceAsync(Guid manifestId, CancellationToken ct) =>
        await db.ManifestOrders.Where(mo => mo.ManifestId == manifestId)
            .Select(mo => (int?)mo.Sequence)
            .MaxAsync(ct) + 1 ?? 1;

    /// <summary>
    /// Sefer toplamlarını yeniden hesaplar. <paramref name="extra"/> henüz kaydedilmemiş
    /// (ekleme anındaki) satırı temsil eder — veritabanı sorgusu onu göremeyeceği için ayrıca eklenir.
    /// </summary>
    private async Task<LoadMetrics> RefreshTotalsAsync(
        Manifest manifest, LoadMetrics? extra, CancellationToken ct)
    {
        var existing = await db.ManifestOrders.AsNoTracking()
            .Where(mo => mo.ManifestId == manifest.Id)
            .Select(mo => new { mo.WeightKg, mo.VolumeM3, mo.Desi, mo.ChargeableWeightKg })
            .ToListAsync(ct);

        var weight = existing.Sum(e => e.WeightKg) + (extra?.WeightKg ?? 0);
        var volume = existing.Sum(e => e.VolumeM3) + (extra?.VolumeM3 ?? 0);
        var chargeable = existing.Sum(e => e.ChargeableWeightKg)
                         + (extra is null ? 0 : CargoUnits.ChargeableWeight(extra.WeightKg, extra.Desi));
        var count = existing.Count + (extra is null ? 0 : 1);

        manifest.SetLoadTotals(weight, volume, chargeable, count);

        return new LoadMetrics(weight, volume, 0, count);
    }

    /// <summary>Aracın azami yükü aşıldıysa uyarı üretir. Engellemez — karar operatörün.</summary>
    /// <summary>
    /// Aracın ekipmanı ve soğutma aralığı yükün gereksinimini karşılıyor mu?
    ///
    /// <para>Kapasite uyarısı gibi bu da <b>engellemez</b>: araç bilgisi çoğu kurulumda eksik
    /// girilidir ve yanlış araç göndermenin bedelini operatör bilir. Ama frigo isteyen yükü
    /// tenteliye koymak sessizce geçmemeli — uyarı görünür olmalı.</para>
    /// </summary>
    private async Task<List<string>> CheckEquipmentAsync(
        Manifest manifest, Guid payloadId, CancellationToken ct) =>
        await CheckEquipmentBulkAsync(manifest, [payloadId], ct);

    private async Task<List<string>> CheckCapacityAsync(Manifest manifest, CancellationToken ct)
    {
        var warnings = new List<string>();
        if (manifest.VehicleId is not { } vehicleId) return warnings;

        var vehicle = await db.Vehicles.AsNoTracking()
            .Where(v => v.Id == vehicleId)
            .Select(v => new { v.MaxPayloadKg, v.PlateNumber })
            .FirstOrDefaultAsync(ct);

        if (vehicle?.MaxPayloadKg is not { } maxPayload || maxPayload <= 0) return warnings;

        if (manifest.TotalWeightKg > maxPayload)
            warnings.Add(
                $"Araç kapasitesi aşıldı: {manifest.TotalWeightKg:N0} kg / {maxPayload:N0} kg "
                + $"({vehicle.PlateNumber}).");
        else if (manifest.TotalWeightKg > maxPayload * 0.9)
            warnings.Add($"Araç kapasitesinin %90'ı doldu ({manifest.TotalWeightKg:N0} / {maxPayload:N0} kg).");

        return warnings;
    }

    private async Task<double> CapacityPercentAsync(Manifest manifest, CancellationToken ct)
    {
        if (manifest.VehicleId is not { } vehicleId) return 0;

        var maxPayload = await db.Vehicles.AsNoTracking()
            .Where(v => v.Id == vehicleId)
            .Select(v => v.MaxPayloadKg)
            .FirstOrDefaultAsync(ct);

        return maxPayload is > 0 ? Math.Round(manifest.TotalWeightKg * 100 / maxPayload.Value, 1) : 0;
    }
}
