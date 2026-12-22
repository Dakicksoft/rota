using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Manifests.Editing;

// ── 1) Elle sefer oluşturma ─────────────────────────────────────────────────

/// <summary>
/// Seçilen siparişlerden, optimizer'a sokmadan sefer planı kurar. Durak sırası verilen sipariş
/// sırasıdır (teslim sırası); alım durakları rotanın başına eklenir. Sevkiyatçının "bu üç
/// sipariş şu araçla, şu sırayla gitsin" dediği durumun karşılığı.
/// </summary>
public sealed record CreateManifestCommand(
    Guid DriverId, Guid? VehicleId, IReadOnlyList<Guid> OrderIds,
    DateTime? ScheduledDate = null, string? Notes = null)
    : IRequest<CreateManifestResult>, IRequiresValidation;

public sealed record CreateManifestResult(
    bool Succeeded, Guid? ManifestId = null, string? Error = null,
    IReadOnlyList<string>? Warnings = null)
{
    public static CreateManifestResult Fail(string error) => new(false, Error: error);
}

public sealed class CreateManifestValidator : AbstractValidator<CreateManifestCommand>
{
    public CreateManifestValidator()
    {
        RuleFor(x => x.DriverId).NotEmpty().WithMessage("Sürücü zorunludur.");
        RuleFor(x => x.OrderIds).NotEmpty().WithMessage("En az bir sipariş seçilmelidir.");
        RuleFor(x => x.OrderIds).Must(ids => ids.Count <= 100)
            .WithMessage("Bir sefere en fazla 100 sipariş eklenebilir.");
        RuleFor(x => x.OrderIds).Must(ids => ids.Distinct().Count() == ids.Count)
            .WithMessage("Aynı sipariş birden çok kez seçilemez.");
    }
}

internal sealed class CreateManifestHandler(
    IApplicationDbContext db, IConsolidationService consolidation, IDateTime dateTime)
    : IRequestHandler<CreateManifestCommand, CreateManifestResult>
{
    public async ValueTask<CreateManifestResult> Handle(
        CreateManifestCommand request, CancellationToken cancellationToken)
    {
        var driver = await db.Drivers.FirstOrDefaultAsync(d => d.Id == request.DriverId, cancellationToken);
        if (driver is null) return CreateManifestResult.Fail("Sürücü bulunamadı.");

        var vehicleId = request.VehicleId ?? driver.VehicleId;

        var orders = await db.Orders
            .Where(o => request.OrderIds.Contains(o.Id))
            .ToListAsync(cancellationToken);

        if (orders.Count != request.OrderIds.Count)
            return CreateManifestResult.Fail("Siparişlerden biri bulunamadı.");

        // Kapanmış ya da başka sürücüye atanmış sipariş sefere alınmaz — UI zaten süzer,
        // ama uç API-öncelikli çağıranlara da aynı kuralı uygulamalı.
        var ineligible = orders
            .Where(o => o.Status is "completed" or "canceled" or "cancelled" || o.DriverAssignedId is not null)
            .Select(o => o.PublicId)
            .ToList();

        if (ineligible.Count > 0)
            return CreateManifestResult.Fail(
                $"Şu siparişler sefere eklenemez (tamamlanmış/iptal ya da sürücüye atanmış): {string.Join(", ", ineligible)}");

        // Aynı sipariş iki aktif seferde birden taşınamaz — yük fiziksel olarak tek araçta.
        // Hem operasyonel (durak) hem ticari (ManifestOrder) bağa bakılır: eski konsolidasyon
        // kayıtları durak taşımaz ama sipariş yine de o seferdedir.
        var alreadyRouted = await db.ManifestStops
            .Where(s => s.OrderId != null && request.OrderIds.Contains(s.OrderId.Value))
            .Join(db.Manifests.Where(m => m.Status != "cancelled"),
                s => s.ManifestId, m => m.Id, (s, m) => s.OrderId!.Value)
            .Union(db.ManifestOrders
                .Where(mo => request.OrderIds.Contains(mo.OrderId))
                .Join(db.Manifests.Where(m => m.Status != "cancelled"),
                    mo => mo.ManifestId, m => m.Id, (mo, m) => mo.OrderId))
            .Distinct()
            .ToListAsync(cancellationToken);

        if (alreadyRouted.Count > 0)
        {
            var publicIds = orders.Where(o => alreadyRouted.Contains(o.Id)).Select(o => o.PublicId);
            return CreateManifestResult.Fail(
                $"Şu siparişler zaten bir seferde: {string.Join(", ", publicIds)}");
        }

        // Alım/teslim yerleri: order → payload → pickup/dropoff place → konum.
        var payloadIds = orders.Select(o => o.PayloadId).Distinct().ToList();
        var payloads = await db.Payloads.AsNoTracking()
            .Where(p => payloadIds.Contains(p.Id))
            .Select(p => new { p.Id, p.PickupId, p.DropoffId })
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var placeIds = payloads.Values
            .SelectMany(p => new[] { p.PickupId, p.DropoffId })
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var locationByPlace = await db.Places.AsNoTracking()
            .Where(pl => placeIds.Contains(pl.Id) && pl.Location != null)
            .Select(pl => new { pl.Id, pl.Location!.X, pl.Location.Y })
            .ToDictionaryAsync(x => x.Id, x => (x.X, x.Y), cancellationToken);

        var missingDropoff = orders
            .Where(o => payloads.GetValueOrDefault(o.PayloadId)?.DropoffId is not { } dropoff
                        || !locationByPlace.ContainsKey(dropoff))
            .Select(o => o.PublicId)
            .ToList();

        if (missingDropoff.Count > 0)
            return CreateManifestResult.Fail(
                $"Teslim adresi ya da konumu eksik: {string.Join(", ", missingDropoff)}");

        var manifest = Manifest.Create(
            driver.Id, vehicleId, request.ScheduledDate ?? dateTime.Now, notes: request.Notes);
        db.Manifests.Add(manifest);

        // Alım durakları rotanın başına — araç önce yükünü alır. Konumu bilinmeyen alım yeri
        // durak olarak eklenmez (rota tahmini bozulmasın); teslim tarafı yukarıda garanti edildi.
        var stops = new List<ManifestStop>();
        var sequence = 1;

        foreach (var pickupPlace in request.OrderIds
                     .Select(id => payloads[orders.First(o => o.Id == id).PayloadId].PickupId)
                     .Where(id => id is not null && locationByPlace.ContainsKey(id.Value))
                     .Select(id => id!.Value)
                     .Distinct())
            stops.Add(ManifestStop.Create(
                manifest.Id, sequence++, placeId: pickupPlace, stopType: "pickup"));

        Guid? firstOrderId = null;
        foreach (var orderId in request.OrderIds)
        {
            var order = orders.First(o => o.Id == orderId);
            firstOrderId ??= orderId;

            stops.Add(ManifestStop.Create(
                manifest.Id, sequence++, orderId: orderId,
                placeId: payloads[order.PayloadId].DropoffId, stopType: "dropoff"));

            order.Assign(driver.Id, vehicleId);
        }

        (double, double)? origin = driver.Location is { } location ? (location.X, location.Y) : null;
        var (totalDistance, totalDuration) = ManifestRouting.RecalculateLegs(stops, locationByPlace, origin);
        manifest.SetTotals(totalDistance, totalDuration, stops.Count);

        foreach (var stop in stops) db.ManifestStops.Add(stop);

        // Yoldaki bir seferi yürüten sürücünün güncel işi taslak seferle ezilmez — konum
        // kırıntıları hâlâ yürüyen sefere bağlanmalı.
        var driverBusy = await db.Manifests.AnyAsync(
            m => m.DriverId == driver.Id && m.Status == "in_progress", cancellationToken);
        if (!driverBusy) driver.AssignToJob(firstOrderId);

        // Ticari bağ (konsolidasyon) aynı kayıt turunda kurulur: durak + atama yazılıp bağ
        // yarıda kalamaz. Servis kaydetmez, uyarıları döndürür.
        var warnings = (await consolidation.LinkOrdersForCommitAsync(
            manifest, request.OrderIds, cancellationToken)).ToList();

        await db.SaveChangesAsync(cancellationToken);

        return new CreateManifestResult(true, manifest.Id, Warnings: warnings.Distinct().ToList());
    }
}

// ── 2) Sürücü/araç değiştirme ───────────────────────────────────────────────

/// <summary>Taslak seferin sürücü/aracını değiştirir; sipariş atamaları da taşınır.</summary>
public sealed record ReassignManifestCommand(Guid ManifestId, Guid DriverId, Guid? VehicleId)
    : IRequest<ReassignManifestResult>;

public sealed record ReassignManifestResult(bool Succeeded, bool NotFound = false, string? Error = null);

internal sealed class ReassignManifestHandler(IApplicationDbContext db)
    : IRequestHandler<ReassignManifestCommand, ReassignManifestResult>
{
    public async ValueTask<ReassignManifestResult> Handle(
        ReassignManifestCommand request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.FirstOrDefaultAsync(m => m.Id == request.ManifestId, cancellationToken);
        if (manifest is null) return new(false, NotFound: true);

        var newDriver = await db.Drivers.FirstOrDefaultAsync(d => d.Id == request.DriverId, cancellationToken);
        if (newDriver is null) return new(false, Error: "Sürücü bulunamadı.");

        var vehicleId = request.VehicleId ?? newDriver.VehicleId;
        var previousDriverId = manifest.DriverId;

        try
        {
            manifest.Reassign(newDriver.Id, vehicleId);
        }
        catch (InvalidOperationException ex)
        {
            return new(false, Error: ex.Message);
        }

        // Seferdeki siparişler yeni sürücüye taşınır; eski sürücünün güncel işi bu seferin
        // bir siparişiyse temizlenir.
        var stopOrders = await db.ManifestStops
            .Where(s => s.ManifestId == manifest.Id && s.OrderId != null)
            .OrderBy(s => s.Sequence)
            .Select(s => s.OrderId!.Value)
            .ToListAsync(cancellationToken);

        var orders = await db.Orders
            .Where(o => stopOrders.Contains(o.Id))
            .ToListAsync(cancellationToken);

        foreach (var order in orders)
            order.Assign(newDriver.Id, vehicleId);

        // Yeni sürücü yoldaki başka bir seferi yürütüyorsa güncel işi ezilmez.
        var newDriverBusy = await db.Manifests.AnyAsync(
            m => m.DriverId == newDriver.Id && m.Status == "in_progress", cancellationToken);
        if (!newDriverBusy) newDriver.AssignToJob(stopOrders.Count > 0 ? stopOrders[0] : null);

        if (previousDriverId is { } oldId && oldId != newDriver.Id
            && await db.Drivers.FirstOrDefaultAsync(d => d.Id == oldId, cancellationToken) is { } oldDriver
            && oldDriver.CurrentJobId is { } currentJob && stopOrders.Contains(currentJob))
            oldDriver.AssignToJob(null);

        // İlk bacak sürücünün konumundan ölçülür; sürücü değişince rota da yeni sürücünün
        // konumundan yeniden hesaplanmalı — İstanbul'daki sürücünün bacağı Ankara'dakine kalmasın.
        await ManifestEditingHelpers.RecalculateLegsAsync(db, manifest, cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        return new(true);
    }
}

// ── 3) Durakları yeniden sıralama ───────────────────────────────────────────

/// <summary>
/// Taslak seferin duraklarını verilen sırayla yeniden dizer, bacak mesafe/sürelerini ve sefer
/// toplamlarını yeniden hesaplar. Yolda seferde sıra değiştirilmez — sürücü rotayı yürütüyor.
/// </summary>
public sealed record ReorderManifestStopsCommand(Guid ManifestId, IReadOnlyList<Guid> StopIds)
    : IRequest<ReorderManifestStopsResult>;

public sealed record ReorderManifestStopsResult(bool Succeeded, bool NotFound = false, string? Error = null);

internal sealed class ReorderManifestStopsHandler(IApplicationDbContext db)
    : IRequestHandler<ReorderManifestStopsCommand, ReorderManifestStopsResult>
{
    public async ValueTask<ReorderManifestStopsResult> Handle(
        ReorderManifestStopsCommand request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.FirstOrDefaultAsync(m => m.Id == request.ManifestId, cancellationToken);
        if (manifest is null) return new(false, NotFound: true);

        if (manifest.Status != "draft")
            return new(false, Error: "Durak sırası yalnız taslak seferde değiştirilebilir.");

        var stops = await db.ManifestStops
            .Where(s => s.ManifestId == manifest.Id)
            .ToListAsync(cancellationToken);

        if (stops.Count != request.StopIds.Count
            || stops.Select(s => s.Id).Except(request.StopIds).Any())
            return new(false, Error: "Durak listesi seferle uyuşmuyor — görünümü yenileyin.");

        var byId = stops.ToDictionary(s => s.Id);
        var ordered = request.StopIds.Select(id => byId[id]).ToList();

        // Teslim durağı, o siparişin yükünün alındığı alım durağının ÖNÜNE alınamaz —
        // fiziksel olarak yürütülemez bir rota kaydedilmemeli.
        var dropoffOrders = ordered
            .Where(s => s.StopType == "dropoff" && s.OrderId is not null)
            .Select(s => s.OrderId!.Value)
            .Distinct()
            .ToList();

        var pickupPlaceByOrder = await db.Orders.AsNoTracking()
            .Where(o => dropoffOrders.Contains(o.Id))
            .Join(db.Payloads, o => o.PayloadId, p => p.Id,
                (o, p) => new { OrderId = o.Id, o.PublicId, p.PickupId })
            .Where(x => x.PickupId != null)
            .ToListAsync(cancellationToken);

        foreach (var link in pickupPlaceByOrder)
        {
            var pickupIndex = ordered.FindIndex(
                s => s.StopType == "pickup" && s.PlaceId == link.PickupId);
            if (pickupIndex < 0) continue;

            var dropoffIndex = ordered.FindIndex(
                s => s.StopType == "dropoff" && s.OrderId == link.OrderId);

            if (dropoffIndex >= 0 && dropoffIndex < pickupIndex)
                return new(false, Error:
                    $"\"{link.PublicId}\" siparişinin teslimi, yükünün alındığı duraktan önce olamaz.");
        }

        await ManifestEditingHelpers.RecalculateLegsAsync(db, manifest, cancellationToken, ordered);

        await db.SaveChangesAsync(cancellationToken);
        return new(true);
    }
}

/// <summary>Sefer düzenleme komutlarının ortak bacak hesabı — sıralama ve yeniden atama aynı yolu kullanır.</summary>
internal static class ManifestEditingHelpers
{
    /// <summary>
    /// Durak bacaklarını ve sefer toplamlarını yeniden hesaplar. <paramref name="orderedStops"/>
    /// verilmezse mevcut sıra korunarak veritabanından okunur; ilk bacak seferin sürücüsünün
    /// güncel konumundan ölçülür.
    /// </summary>
    public static async Task RecalculateLegsAsync(
        IApplicationDbContext db, Manifest manifest, CancellationToken cancellationToken,
        List<ManifestStop>? orderedStops = null)
    {
        orderedStops ??= await db.ManifestStops
            .Where(s => s.ManifestId == manifest.Id)
            .OrderBy(s => s.Sequence)
            .ToListAsync(cancellationToken);

        var placeIds = orderedStops
            .Where(s => s.PlaceId is not null)
            .Select(s => s.PlaceId!.Value)
            .Distinct()
            .ToList();

        var locationByPlace = await db.Places.AsNoTracking()
            .Where(pl => placeIds.Contains(pl.Id) && pl.Location != null)
            .Select(pl => new { pl.Id, pl.Location!.X, pl.Location.Y })
            .ToDictionaryAsync(x => x.Id, x => (x.X, x.Y), cancellationToken);

        (double, double)? origin = null;
        if (manifest.DriverId is { } driverId)
        {
            var driverLocation = await db.Drivers.AsNoTracking()
                .Where(d => d.Id == driverId && d.Location != null)
                .Select(d => new { d.Location!.X, d.Location.Y })
                .FirstOrDefaultAsync(cancellationToken);

            if (driverLocation is not null) origin = (driverLocation.X, driverLocation.Y);
        }

        var (totalDistance, totalDuration) = ManifestRouting.RecalculateLegs(orderedStops, locationByPlace, origin);
        manifest.SetTotals(totalDistance, totalDuration, orderedStops.Count);
    }
}
