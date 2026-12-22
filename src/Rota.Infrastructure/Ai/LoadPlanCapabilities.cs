using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.LoadPlans;
using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Infrastructure.Ai;

/// <summary>
/// Araçların yük alanı kapasitesi — "hangi araca sığar" sorularının temeli. Kasa ölçüsü
/// tanımlanmamış araçlar ayrıca işaretlenir, çünkü onlarda plan üretilemez.
/// </summary>
public sealed class VehicleCapacityCapability(IApplicationDbContext db) : IAiCapability
{
    public string Name => "vehicle.capacity";
    public AiCapabilityKind Kind => AiCapabilityKind.Context;
    public string Description =>
        "Araçların yük alanı ölçülerini (mm) ve azami yükünü (kg) döndürür; kasa ölçüsü tanımlı " +
        "olmayan araçları da bildirir (o araçlarda yükleme planı üretilemez).";
    public string RequiredPermission => Permissions.FleetOpsListVehicle;
    public string? ArgumentsSchema => null;

    public async Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var vehicles = await db.Vehicles.AsNoTracking()
            .Select(v => new
            {
                id = v.Id,
                name = v.Name,
                plate = v.PlateNumber,
                bodyType = v.BodyType,
                bayLengthMm = v.CargoBayLengthMm,
                bayWidthMm = v.CargoBayWidthMm,
                bayHeightMm = v.CargoBayHeightMm,
                maxPayloadKg = v.MaxPayloadKg,
            })
            .ToListAsync(cancellationToken);

        var configured = vehicles.Where(v => v.bayLengthMm > 0).ToList();
        var missing = vehicles.Where(v => v.bayLengthMm is null or 0).Select(v => v.name).ToList();

        return AiCapabilityResult.Ok(
            CapabilityJson.Serialize(new
            {
                planReady = configured.Count,
                vehicles = configured,
                withoutCargoBay = missing,
            }),
            $"{configured.Count}/{vehicles.Count} araçta kasa ölçüsü tanımlı");
    }
}

/// <summary>Mevcut yükleme planlarının özeti — doluluk, aks ve sığmayan parça durumu.</summary>
public sealed class LoadPlanSummaryCapability(IApplicationDbContext db) : IAiCapability
{
    public string Name => "load.plans";
    public AiCapabilityKind Kind => AiCapabilityKind.Context;
    public string Description =>
        "Son yükleme planlarını özetler: hacim/ağırlık doluluğu, sığmayan parça sayısı, aks dengesi " +
        "ve ağırlık merkezinin yanal sapması. Opsiyonel argüman: {\"limit\":10}.";
    public string RequiredPermission => Permissions.FleetOpsListLoadPlan;
    public string? ArgumentsSchema => """{"type":"object","properties":{"limit":{"type":"integer"}}}""";

    public async Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var limit = Math.Clamp(CapabilityArguments.Parse(argumentsJson).GetInt("limit") ?? 10, 1, 25);

        var plans = await db.LoadPlans.AsNoTracking()
            .OrderByDescending(p => p.Created)
            .Take(limit)
            .Select(p => new
            {
                id = p.Id,
                name = p.Name,
                source = p.Source.ToString(),
                volumePercent = p.VolumeUtilizationPercent,
                weightPercent = p.WeightUtilizationPercent,
                totalWeightKg = p.TotalWeightKg,
                unplaced = p.UnplacedCount,
                axleOk = p.IsAxleBalanceValid,
                lateralOffsetPercent = p.LateralOffsetPercent,
            })
            .ToListAsync(cancellationToken);

        return AiCapabilityResult.Ok(
            CapabilityJson.Serialize(new { count = plans.Count, plans }),
            $"{plans.Count} yükleme planı");
    }
}

/// <summary>
/// Siparişin ya da sefer planının kolilerini bir araca yerleştirir (yükleme planı üretir).
/// Plan üretmek veri yazan bir işlemdir; bu yüzden <b>önizlenip kullanıcı onayıyla</b> uygulanır.
/// </summary>
public sealed class CreateLoadPlanCapability(IApplicationDbContext db, ISender sender) : IAiActionCapability
{
    public string Name => "load.plan";
    public AiCapabilityKind Kind => AiCapabilityKind.Action;
    public string Description =>
        "Bir siparişin veya sefer planının kolilerini araca yerleştirerek 3B yükleme planı üretir. " +
        "Argümanlar: {\"source\":\"order|manifest\",\"sourceId\":\"guid\",\"vehicleId\":\"guid\"}. " +
        "Sefer planında araç verilmezse sefere atanmış araç kullanılır. " +
        "Kullanıcı paletleme isterse koliler önce palete dizilir: pallet \"auto\" (en uygun tip) ya da " +
        $"tip kodu ({PalletCodes}); isteğe bağlı palletMaxHeightCm (palet dahil), " +
        "palletSharing (stop: aynı durak, order: sipariş başına, mixed: karışık) ve palletTiers (1 ya da 2). " +
        "Paletleme istenmediyse pallet verilmez.";
    public string RequiredPermission => Permissions.FleetOpsCreateLoadPlan;
    public string? ArgumentsSchema =>
        """{"type":"object","required":["source","sourceId"],"properties":{"source":{"type":"string","enum":["order","manifest"]},"sourceId":{"type":"string"},"vehicleId":{"type":"string"},"pallet":{"type":"string","description":"none, auto ya da palet tipi kodu"},"palletMaxHeightCm":{"type":"integer"},"palletSharing":{"type":"string","enum":["stop","order","mixed"]},"palletTiers":{"type":"integer","enum":[1,2]}}}""";

    private static string PalletCodes => string.Join(", ", PalletStandards.All.Select(p => p.Code));

    public async Task<AiActionPreview> PreviewAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var (source, sourceId, vehicleId, palletizing, error) = ParseArguments(argumentsJson);
        if (error is not null) return new AiActionPreview(false, error, error);

        if (source == "order")
        {
            var order = await db.Orders.AsNoTracking()
                .Where(o => o.Id == sourceId)
                .Select(o => new { o.PublicId, o.PayloadId })
                .FirstOrDefaultAsync(cancellationToken);

            if (order is null) return Fail("Sipariş bulunamadı.");
            if (vehicleId is null) return Fail("Sipariş planı için araç belirtilmelidir.");

            var vehicleError = await ValidateVehicleAsync(vehicleId.Value, cancellationToken);
            if (vehicleError is not null) return Fail(vehicleError);

            // Ölçüsü girilmemiş koliler plana giremez; kullanıcı önceden bilsin.
            var parcels = await db.Parcels.AsNoTracking()
                .Where(p => p.PayloadId == order.PayloadId)
                .Select(p => new { p.Length, p.Width, p.Height })
                .ToListAsync(cancellationToken);

            var measurable = parcels.Count(p => p.Length > 0 && p.Width > 0 && p.Height > 0);
            if (measurable == 0) return Fail("Siparişte ölçüsü girilmiş koli yok.");

            var skipped = parcels.Count - measurable;
            return new AiActionPreview(true,
                $"{order.PublicId} siparişinin {measurable} kolisi için yükleme planı üretilecek"
                + (skipped > 0 ? $" ({skipped} koli ölçüsüz olduğu için hariç)." : ".")
                + Describe(palletizing));
        }

        var manifest = await db.Manifests.AsNoTracking()
            .Where(m => m.Id == sourceId)
            .Select(m => new { m.PublicId, m.VehicleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (manifest is null) return Fail("Sefer planı bulunamadı.");

        var targetVehicle = vehicleId ?? manifest.VehicleId;
        if (targetVehicle is null) return Fail("Sefere araç atanmamış; araç belirtilmelidir.");

        var vehicleProblem = await ValidateVehicleAsync(targetVehicle.Value, cancellationToken);
        if (vehicleProblem is not null) return Fail(vehicleProblem);

        var stopCount = await db.ManifestStops.AsNoTracking()
            .CountAsync(s => s.ManifestId == sourceId && s.OrderId != null, cancellationToken);

        if (stopCount == 0) return Fail("Sefer planında sipariş yok.");

        return new AiActionPreview(true,
            $"{manifest.PublicId} seferindeki {stopCount} durağın kolileri için yükleme planı üretilecek " +
            "(teslim sırası korunur)." + Describe(palletizing));
    }

    public async Task<AiCapabilityResult> ApplyAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var (source, sourceId, vehicleId, palletizing, error) = ParseArguments(argumentsJson);
        if (error is not null) return AiCapabilityResult.Failure(error);

        var planId = source == "order"
            ? vehicleId is { } v
                ? await sender.Send(new CreateLoadPlanFromOrderCommand(sourceId, v, Palletizing: palletizing), cancellationToken)
                : null
            : await sender.Send(new CreateLoadPlanFromManifestCommand(sourceId, vehicleId, Palletizing: palletizing), cancellationToken);

        if (planId is null)
            return AiCapabilityResult.Failure("Plan üretilemedi (araç ölçüsü ya da koli ölçüleri eksik olabilir).");

        var saved = await db.LoadPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId, cancellationToken);
        var plan = saved is null ? null : new
        {
            saved.Name,
            saved.VolumeUtilizationPercent,
            saved.WeightUtilizationPercent,
            saved.UnplacedCount,
            saved.IsAxleBalanceValid,
            saved.LateralOffsetPercent,
            PalletCount = saved.Pallets?.Count,
            PalletType = saved.Pallets?.FirstOrDefault()?.Type.Name,
        };

        var summary = plan is null
            ? "Yükleme planı oluşturuldu."
            : $"{plan.Name}: hacim %{plan.VolumeUtilizationPercent:0.0}, ağırlık %{plan.WeightUtilizationPercent:0.0}"
              + (plan.PalletCount > 0 ? $", {plan.PalletCount} palet ({plan.PalletType})" : "")
              + (plan.UnplacedCount > 0 ? $", {plan.UnplacedCount} parça sığmadı" : ", tüm parçalar yerleşti")
              + (plan.IsAxleBalanceValid ? "" : ", aks yükü limit dışı");

        return AiCapabilityResult.Ok(CapabilityJson.Serialize(new { planId, plan }), summary);
    }

    public Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default) =>
        ApplyAsync(argumentsJson, cancellationToken);

    /// <summary>Araç var mı ve kasa ölçüsü tanımlı mı — plan üretiminin ön koşulu.</summary>
    private async Task<string?> ValidateVehicleAsync(Guid vehicleId, CancellationToken cancellationToken)
    {
        var vehicle = await db.Vehicles.AsNoTracking()
            .Where(v => v.Id == vehicleId)
            .Select(v => new { v.Name, v.CargoBayLengthMm })
            .FirstOrDefaultAsync(cancellationToken);

        if (vehicle is null) return "Araç bulunamadı.";

        return vehicle.CargoBayLengthMm is > 0
            ? null
            : $"{vehicle.Name} aracının kasa ölçüsü tanımlı değil; önce gövde tipi atanmalı.";
    }

    private static AiActionPreview Fail(string reason) => new(false, reason, reason);

    private static string Describe(PalletizingOptions? palletizing) => palletizing is null
        ? ""
        : $" Koliler önce palete dizilecek: {palletizing.FixedType?.Name ?? "en uygun palet tipi"}, "
          + $"palet dahil en fazla {palletizing.MaxHeightMm / 10} cm"
          + (palletizing.StackTiers > 1 ? ", iki kata kadar istif." : ".");

    private static (string Source, Guid SourceId, Guid? VehicleId, PalletizingOptions? Palletizing, string? Error)
        ParseArguments(string? json)
    {
        var args = CapabilityArguments.Parse(json);

        var source = args.GetString("source")?.Trim().ToLowerInvariant();
        if (source is not ("order" or "manifest"))
            return ("", Guid.Empty, null, null, "Kaynak 'order' veya 'manifest' olmalıdır.");

        if (args.GetGuid("sourceId") is not { } sourceId)
            return ("", Guid.Empty, null, null, "Kaynak kaydın kimliği belirtilmedi.");

        var pallet = args.GetString("pallet")?.Trim();
        if (string.IsNullOrEmpty(pallet) || pallet.Equals("none", StringComparison.OrdinalIgnoreCase))
            return (source, sourceId, args.GetGuid("vehicleId"), null, null);

        // Bilinmeyen tip sessizce otomatiğe dönmez: kullanıcı onayladığı paletin kullanıldığını bilmeli.
        if (!pallet.Equals(PalletStandards.Auto, StringComparison.OrdinalIgnoreCase) && PalletStandards.Find(pallet) is null)
            return ("", Guid.Empty, null, null, $"Palet tipi tanınmadı: {pallet}. Geçerli tipler: auto, {PalletCodes}.");

        var defaults = new PalletizingOptions();
        var palletizing = (defaults with
        {
            TypeCode = pallet,
            MaxHeightMm = args.GetInt("palletMaxHeightCm") is { } cm and > 0 and < 1_000 ? cm * 10 : defaults.MaxHeightMm,
            Sharing = args.GetString("palletSharing")?.Trim().ToLowerInvariant() switch
            {
                "order" => PalletSharing.ByOrder,
                "mixed" => PalletSharing.Mixed,
                _ => PalletSharing.ByStop,
            },
            StackTiers = args.GetInt("palletTiers") ?? defaults.StackTiers,
        }).Normalized();

        return (source, sourceId, args.GetGuid("vehicleId"), palletizing, null);
    }
}
