using System.Text.Json;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Packing;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Application.Features.LoadPlans;

// ── DTO'lar ──────────────────────────────────────────────────────────────────

public sealed record LoadPlanDto(
    Guid Id, string PublicId, string Name, Guid VehicleId, LoadPlanSource Source, Guid? SourceId,
    int BayLengthMm, int BayWidthMm, int BayHeightMm, int MaxPayloadKg,
    double VolumeUtilizationPercent, double WeightUtilizationPercent, double TotalWeightKg,
    bool IsAxleBalanceValid, double FrontAxleLoadKg, double RearAxleLoadKg,
    int UnplacedCount, string? UnplacedItems,
    double? CentreOfGravityXMm, double? CentreOfGravityYMm, double? CentreOfGravityZMm,
    double? LateralOffsetPercent, double? LongitudinalPositionPercent,
    DateTime? Created,
    int? MaxFrontAxleLoadKg = null, int? MaxRearAxleLoadKg = null, CargoBodyType? BodyType = null,
    PackingOptions? Options = null, DateTime? LoadingCompletedAt = null,
    Guid? SplitGroupId = null, int? SplitIndex = null, int? SplitCount = null);

public sealed record LoadPlanItemDto(
    Guid Id, Guid? ParcelId, Guid? OrderId, string Label, string? Sku,
    int X, int Y, int Z, int LengthMm, int WidthMm, int HeightMm,
    double WeightKg, int PackingSequence,
    StackingRule StackingRule, double? MaxStackWeightOnTopKg, int? DeliverySequence,
    AllowedRotations AllowedRotations, DateTime? LoadedAt = null, string? LoadedByName = null,
    bool IsPinned = false, bool IsOnRamp = false, int? PalletNumber = null);

/// <summary>Yükleme planının ayrıntısı.</summary>
/// <param name="Floor">Taban kullanımı (yük boyu, LDM, palet yeri); yerleşim boşsa null.</param>
/// <param name="BlockedDeliveryCount">Ara durakta önündeki/üstündeki yük yüzünden çıkarılamayan parça.</param>
/// <param name="TipRiskCount">Dar yönünde iki yanı da boş duran narin parça (devrilme riski).</param>
/// <param name="Steps">Rampada uygulanan yükleme adımları (art arda gelen aynı kalemler bir adım).</param>
/// <param name="Axles">Gerçek aks geometrisiyle aks ve bölge yükleri; araçta geometri yoksa null.</param>
public sealed record LoadPlanDetailDto(
    LoadPlanDto Plan, IReadOnlyList<LoadPlanItemDto> Items, FloorMetrics? Floor = null,
    int BlockedDeliveryCount = 0, int TipRiskCount = 0, IReadOnlyList<LoadingStep>? Steps = null,
    AxleReport? Axles = null, AxleProfile? AxleProfile = null,
    IReadOnlyList<PalletLoad>? Pallets = null);

/// <summary>Serbest planlayıcıdan gelen kalem girdisi (ölçüler mm, ağırlık kg).</summary>
public sealed record ManualCargoInput(
    string Label, int LengthMm, int WidthMm, int HeightMm, double WeightKg,
    int Quantity = 1, string? Sku = null,
    StackingRule StackingRule = StackingRule.Stackable,
    AllowedRotations AllowedRotations = AllowedRotations.RotateXY,
    double? MaxStackWeightOnTopKg = null,
    int? MaxStackCount = null,
    string? Group = null,
    int? DeliverySequence = null);

// ── Ortak yardımcılar ────────────────────────────────────────────────────────

public static class LoadPlanMapper
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static LoadPlanDto ToDto(LoadPlan p) => new(
        p.Id, p.PublicId, p.Name, p.VehicleId, p.Source, p.SourceId,
        p.BayLengthMm, p.BayWidthMm, p.BayHeightMm, p.MaxPayloadKg,
        p.VolumeUtilizationPercent, p.WeightUtilizationPercent, p.TotalWeightKg,
        p.IsAxleBalanceValid, p.FrontAxleLoadKg, p.RearAxleLoadKg,
        p.UnplacedCount, p.UnplacedItems,
        p.CentreOfGravityXMm, p.CentreOfGravityYMm, p.CentreOfGravityZMm,
        p.LateralOffsetPercent, p.LongitudinalPositionPercent,
        p.Created,
        p.MaxFrontAxleLoadKg, p.MaxRearAxleLoadKg, p.BodyType, p.PackingOptions, p.LoadingCompletedAt,
        p.SplitGroupId, p.SplitIndex, p.SplitCount);

    public static LoadPlanItemDto ToDto(LoadPlanItem i) => new(
        i.Id, i.ParcelId, i.OrderId, i.Label, i.Sku,
        i.PositionX, i.PositionY, i.PositionZ, i.LengthMm, i.WidthMm, i.HeightMm,
        i.WeightKg, i.PackingSequence,
        i.StackingRule, i.MaxStackWeightOnTopKg, i.DeliverySequence, i.AllowedRotations,
        i.LoadedAt, i.LoadedByName, i.IsPinned, i.IsOnRamp, i.PalletNumber);

    public static PlacedItem ToPlaced(LoadPlanItem i) => new(
        i.Id, i.Label, i.Position, i.Dimensions,
        i.WeightKg, i.PackingSequence, i.ParcelId, i.OrderId, i.Sku,
        i.StackingRule, i.MaxStackWeightOnTopKg, i.DeliverySequence, i.AllowedRotations);

    /// <summary>Plan ve kalemlerinden detay; türetilen taban ölçüleri her okumada hesaplanır.</summary>
    public static LoadPlanDetailDto ToDetail(LoadPlan plan, IReadOnlyList<LoadPlanItem> items)
    {
        // Rampadaki kalemler kasada değildir: taban, risk ve adım hesaplarına girmez.
        var placed = items.Where(i => !i.IsOnRamp).Select(ToPlaced).ToList();
        return new(
            ToDto(plan), items.Select(ToDto).ToList(),
            PlacementRules.ComputeFloorMetrics(plan.Bay, placed, plan.DeckHeightMm),
            plan.PackingOptions.EnforcesRoute ? PlacementRules.CountBlockedDeliveries(placed) : 0,
            PlacementRules.CountTipRisks(plan.Bay, placed, plan.GapMm),
            LoadingSteps.Build(plan.Bay, placed),
            AxlesOf(plan, placed), plan.AxleProfile, plan.Pallets);
    }

    /// <summary>Planın dondurulmuş aks geometrisiyle aks raporu; geometri yoksa null.</summary>
    public static AxleReport? AxlesOf(LoadPlan plan, IReadOnlyList<PlacedItem> placed) =>
        AxleLoads.Compute(new CargoBaySpec
        {
            Bay = plan.Bay, MaxPayloadKg = plan.MaxPayloadKg,
            MaxFrontAxleLoadKg = plan.MaxFrontAxleLoadKg, MaxRearAxleLoadKg = plan.MaxRearAxleLoadKg,
            Axles = plan.AxleProfile,
        }, placed);

    public static string SerializeUnplaced(IReadOnlyList<UnplacedItem> unplaced) =>
        JsonSerializer.Serialize(unplaced.Select(u => new { u.Label, u.Reason }), Json);

    /// <summary>
    /// Fleet-Ops kolisini planlama girdisine çevirir. Koli ölçüleri serbest birimde
    /// (<c>DimensionsUnit</c>) tutulduğundan milimetreye dönüştürülür; ölçüsü olmayan koli
    /// planlanamaz ve çağıran tarafından "eksik" olarak raporlanır.
    /// </summary>
    public static CargoItemInput? ToCargoInput(
        Guid parcelId, Guid? orderId, string label, string? sku,
        double? length, double? width, double? height, string? dimensionsUnit,
        double? weight, string? weightUnit, int? deliverySequence = null)
    {
        if (length is not { } l || width is not { } w || height is not { } h) return null;
        if (l <= 0 || w <= 0 || h <= 0) return null;

        var factor = DimensionFactorToMm(dimensionsUnit);

        return new CargoItemInput
        {
            Id = parcelId,
            ParcelId = parcelId,
            OrderId = orderId,
            Label = label,
            Sku = sku,
            Dimensions = new Dimensions3D(
                (int)Math.Round(l * factor), (int)Math.Round(w * factor), (int)Math.Round(h * factor)),
            WeightKg = ToKilograms(weight ?? 0, weightUnit),
            Quantity = 1,
            DeliverySequence = deliverySequence,
        };
    }

    /// <summary>Uzunluk birimini milimetre katsayısına çevirir; bilinmeyen birim cm sayılır.</summary>
    private static double DimensionFactorToMm(string? unit) => unit?.Trim().ToLowerInvariant() switch
    {
        "mm" => 1,
        "cm" or null or "" => 10,
        "dm" => 100,
        "m" => 1_000,
        "in" or "inch" => 25.4,
        "ft" => 304.8,
        _ => 10,
    };

    /// <summary>Ağırlığı kilograma çevirir; bilinmeyen birim kg sayılır.</summary>
    private static double ToKilograms(double weight, string? unit) => unit?.Trim().ToLowerInvariant() switch
    {
        "g" or "gr" => weight / 1_000,
        "kg" or null or "" => weight,
        "t" or "ton" => weight * 1_000,
        "lb" => weight * 0.453_592_37,
        _ => weight,
    };
}

/// <summary>Planı üretip kalıcılaştıran ortak akış — üç bağlam da bunu kullanır.</summary>
internal static class LoadPlanBuilder
{
    public static async Task<Guid?> BuildAndSaveAsync(
        IApplicationDbContext db, IBinPackingEngine engine,
        Guid vehicleId, string name, LoadPlanSource source, Guid? sourceId,
        IReadOnlyList<CargoItemInput> items, string? notes,
        PackingOptions? options, CancellationToken cancellationToken, PalletizingOptions? palletizing = null)
    {
        options = (options ?? PackingOptions.Default).Normalized();
        var vehicle = await db.Vehicles.AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == vehicleId, cancellationToken);

        if (vehicle?.CargoBay is not { } bay) return null;

        var spec = SpecOf(vehicle, bay);

        // Paletlemede iki aşama: koliler palete, dolu paletler (ve sığmayan koliler) araca.
        var palletized = palletizing is null
            ? null
            : await Palletizer.PlanAsync(engine, items, palletizing.Normalized(), options, spec, cancellationToken);

        var result = palletized?.Result ?? await engine.PackAsync(
            new BinPackingRequest(spec, items, Options: options), cancellationToken);

        var plan = AddPlan(
            db, vehicle, spec, name, source, sourceId, notes, options, result, palletized?.Load.Pallets);
        await db.SaveChangesAsync(cancellationToken);
        return plan.Id;
    }

    /// <summary>Yerleşim sonucunu plan ve kalem satırlarına çevirip bağlama ekler; kaydetmek çağırana aittir.</summary>
    public static LoadPlan AddPlan(
        IApplicationDbContext db, Vehicle vehicle, CargoBaySpec spec, string name,
        LoadPlanSource source, Guid? sourceId, string? notes, PackingOptions options,
        BinPackingResult result, IReadOnlyList<PalletLoad>? pallets)
    {
        var palletNumbers = pallets?.ToDictionary(p => p.Code, p => p.Number);
        var plan = LoadPlan.Create(
            name, vehicle.Id, spec.Bay, spec.MaxPayloadKg, source, sourceId, notes,
            spec.MaxFrontAxleLoadKg, spec.MaxRearAxleLoadKg, vehicle.BodyType, options,
            vehicle.DeckHeightMm ?? (vehicle.BodyType is { } type ? CargoBodyPresets.Find(type)?.DeckHeightMm : null),
            vehicle.AxleProfile);
        plan.SetResult(
            result.VolumeUtilizationPercent, result.WeightUtilizationPercent, result.TotalWeightKg,
            result.IsAxleBalanceValid, result.FrontAxleLoadKg, result.RearAxleLoadKg,
            result.UnplacedItems.Count,
            result.UnplacedItems.Count == 0 ? null : LoadPlanMapper.SerializeUnplaced(result.UnplacedItems));

        plan.SetCentreOfGravity(
            result.CentreOfGravity?.XMm, result.CentreOfGravity?.YMm, result.CentreOfGravity?.ZMm,
            result.CentreOfGravity?.LateralOffsetPercent, result.CentreOfGravity?.LongitudinalPositionPercent);

        if (pallets is not null) plan.SetPallets(pallets);
        db.LoadPlans.Add(plan);

        foreach (var placed in result.PlacedItems)
            db.LoadPlanItems.Add(LoadPlanItem.Create(
                plan.Id, placed.Label, placed.Position, placed.OrientedDimensions,
                placed.WeightKg, placed.PackingSequence, placed.ParcelId, placed.OrderId, placed.Sku,
                placed.StackingRule, placed.MaxStackWeightOnTopKg, placed.DeliverySequence,
                placed.AllowedRotations,
                placed.Sku is { } code && palletNumbers is not null && palletNumbers.TryGetValue(code, out var number)
                    ? number : null));

        return plan;
    }

    /// <summary>Aracın yük alanı, sınırları ve aks geometrisi.</summary>
    public static CargoBaySpec SpecOf(Vehicle vehicle, Dimensions3D bay) => new()
    {
        Bay = bay,
        MaxPayloadKg = vehicle.MaxPayloadKg ?? 0,
        MaxFrontAxleLoadKg = vehicle.MaxFrontAxleLoadKg,
        MaxRearAxleLoadKg = vehicle.MaxRearAxleLoadKg,
        Axles = vehicle.AxleProfile,
        DoorWidthMm = vehicle.DoorWidthMm,
        DoorHeightMm = vehicle.DoorHeightMm,
    };

    /// <summary>Serbest planlayıcı kalemlerini planlama girdisine çevirir.</summary>
    public static List<CargoItemInput> FromManual(IReadOnlyList<ManualCargoInput> items) =>
        items.Select(i => new CargoItemInput
        {
            Id = Guid.CreateVersion7(),
            Label = i.Label,
            Sku = i.Sku,
            Dimensions = new Dimensions3D(i.LengthMm, i.WidthMm, i.HeightMm),
            WeightKg = i.WeightKg,
            Quantity = i.Quantity,
            StackingRule = i.StackingRule,
            AllowedRotations = i.AllowedRotations,
            MaxStackWeightOnTopKg = i.MaxStackWeightOnTopKg,
            MaxStackCount = i.MaxStackCount,
            // Serbest planda grup bir siparişin yerini tutar: aynı ad aynı kimliği alır, böylece
            // sipariş bloğu kipi ve 3B renklendirme grubu tek parça görür.
            OrderId = GroupId(i.Group),
            DeliverySequence = i.DeliverySequence is > 0 ? i.DeliverySequence : null,
        }).ToList();

    /// <summary>Grup adından kararlı kimlik (büyük/küçük harf ve boşluk duyarsız); boşsa null.</summary>
    internal static Guid? GroupId(string? group)
    {
        if (string.IsNullOrWhiteSpace(group)) return null;

        var bytes = System.Security.Cryptography.MD5.HashData(
            System.Text.Encoding.UTF8.GetBytes("rota-manual-group:" + group.Trim().ToUpperInvariant()));
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x30);   // sürüm 3 (ad tabanlı)
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);   // RFC 4122 varyantı
        return new Guid(bytes, bigEndian: true);
    }

    /// <summary>Karşılaştırmaların yükü: serbest kalemler, sipariş ya da sefer planı.</summary>
    public static async Task<List<CargoItemInput>?> ReadSourceAsync(
        IApplicationDbContext db, IReadOnlyList<ManualCargoInput>? manual, Guid? orderId, Guid? manifestId,
        CancellationToken cancellationToken, IReadOnlyList<ManifestOrderChoice>? orders = null)
    {
        if (manual is { Count: > 0 }) return FromManual(manual);
        if (orderId is { } order) return (await ReadOrderAsync(db, order, cancellationToken))?.Items;
        if (manifestId is { } manifest) return (await ReadManifestAsync(db, manifest, cancellationToken, orders))?.Items;
        return null;
    }

    /// <summary>Siparişin ölçülü kolileri; sipariş yoksa ya da ölçülü kolisi yoksa null.</summary>
    public static async Task<(List<CargoItemInput> Items, string PublicId)?> ReadOrderAsync(
        IApplicationDbContext db, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.Id, o.PublicId, o.PayloadId })
            .FirstOrDefaultAsync(cancellationToken);

        if (order is null) return null;

        var items = await ReadParcelsAsync(
            db, [order.PayloadId], new Dictionary<Guid, Guid> { [order.PayloadId] = order.Id }, cancellationToken);

        return items.Count == 0 ? null : (items, order.PublicId);
    }

    /// <summary>
    /// Sefer planındaki bütün siparişlerin ölçülü kolileri, durak sırasıyla. Durak sırası teslim
    /// sırasıdır: 1. durak ilk boşaltılır, o siparişin yükü kapıya en yakın istiflenmelidir (LIFO).
    /// </summary>
    public static async Task<(List<CargoItemInput> Items, string PublicId, Guid? VehicleId, int OrderCount)?>
        ReadManifestAsync(
            IApplicationDbContext db, Guid manifestId, CancellationToken cancellationToken,
            IReadOnlyList<ManifestOrderChoice>? choices = null)
    {
        var manifest = await db.Manifests.AsNoTracking()
            .Where(m => m.Id == manifestId)
            .Select(m => new { m.Id, m.PublicId, m.VehicleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (manifest is null) return null;

        var stops = await db.ManifestStops.AsNoTracking()
            .Where(s => s.ManifestId == manifestId && s.OrderId != null)
            .Select(s => new { OrderId = s.OrderId!.Value, s.Sequence })
            .ToListAsync(cancellationToken);

        var orderToDeliverySequence = stops
            .GroupBy(s => s.OrderId)
            .ToDictionary(g => g.Key, g => g.Min(x => x.Sequence));

        if (choices is { Count: > 0 })
        {
            // Yalnız bu seferin siparişleri seçilebilir; başka kimlik varsa istek geçersizdir.
            if (choices.Any(c => !orderToDeliverySequence.ContainsKey(c.OrderId))) return null;
            orderToDeliverySequence = choices.GroupBy(c => c.OrderId)
                .ToDictionary(g => g.Key, g => g.First().DeliverySequence);
        }

        var orderIds = orderToDeliverySequence.Keys.ToList();
        if (orderIds.Count == 0) return null;

        var orders = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.PayloadId })
            .ToListAsync(cancellationToken);

        var payloadToOrder = orders.ToDictionary(o => o.PayloadId, o => o.Id);

        var items = await ReadParcelsAsync(
            db, payloadToOrder.Keys.ToList(), payloadToOrder, cancellationToken, orderToDeliverySequence);

        return items.Count == 0 ? null : (items, manifest.PublicId, manifest.VehicleId, orderIds.Count);
    }

    /// <summary>Bir yükün (payload) kolilerini planlama girdisine çevirir.</summary>
    public static async Task<List<CargoItemInput>> ReadParcelsAsync(
        IApplicationDbContext db, IReadOnlyList<Guid> payloadIds,
        Dictionary<Guid, Guid>? payloadToOrder, CancellationToken cancellationToken,
        Dictionary<Guid, int>? orderToDeliverySequence = null)
    {
        var parcels = await db.Parcels.AsNoTracking()
            .Where(p => payloadIds.Contains(p.PayloadId))
            .Select(p => new
            {
                p.Id, p.PayloadId, p.Name, p.Sku,
                p.Length, p.Width, p.Height, p.DimensionsUnit,
                p.Weight, p.WeightUnit,
            })
            .ToListAsync(cancellationToken);

        return parcels
            .Select(p =>
            {
                Guid? orderId = payloadToOrder is not null && payloadToOrder.TryGetValue(p.PayloadId, out var id)
                    ? id : null;

                // Teslim sırası siparişin sefer planındaki durak sırasından gelir; tek sipariş
                // planlarında sıra kısıtı uygulanmaz (null).
                int? deliverySequence = orderId is { } o && orderToDeliverySequence is not null
                                        && orderToDeliverySequence.TryGetValue(o, out var seq) ? seq : null;

                return LoadPlanMapper.ToCargoInput(
                    p.Id, orderId, p.Name, p.Sku,
                    p.Length, p.Width, p.Height, p.DimensionsUnit, p.Weight, p.WeightUnit, deliverySequence);
            })
            .OfType<CargoItemInput>()
            .ToList();
    }
}

// ── 1) Serbest planlayıcı ────────────────────────────────────────────────────

/// <summary>Elle girilen kalemlerden plan üretir (deneme/simülasyon ekranı).</summary>
public sealed record CreateManualLoadPlanCommand(
    Guid VehicleId, string Name, IReadOnlyList<ManualCargoInput> Items, string? Notes = null,
    PackingOptions? Options = null, PalletizingOptions? Palletizing = null)
    : IRequest<Guid?>, IRequiresValidation;

public sealed class CreateManualLoadPlanValidator : AbstractValidator<CreateManualLoadPlanCommand>
{
    public CreateManualLoadPlanValidator()
    {
        RuleFor(x => x.VehicleId).NotEmpty().WithMessage("Araç zorunludur.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Plan adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Items).NotEmpty().WithMessage("En az bir kalem gereklidir.");

        // Üst sınırlar kaynak korumasıdır: motor adetleri tek tek birimlere açar ve elle taşıma
        // doğrulaması parça sayısında karesel çalışır — sınırsız kalem, ucuz isteklerle sürekli
        // CPU yükü üretmenin yolu olurdu. Bir dorse pratikte ~45 palet alır; sınırlar cömert.
        RuleFor(x => x.Items).Must(items => items.Count <= 300)
            .WithMessage("En fazla 300 kalem girilebilir.");
        RuleFor(x => x.Items).Must(items => items.Sum(i => (long)Math.Max(1, i.Quantity)) <= 2_000)
            .WithMessage("Toplam parça adedi 2000'i aşamaz.");

        RuleForEach(x => x.Items).ChildRules(i =>
        {
            i.RuleFor(x => x.Label).NotEmpty().WithMessage("Kalem adı zorunludur.");
            i.RuleFor(x => x.LengthMm).GreaterThan(0).WithMessage("Uzunluk sıfırdan büyük olmalıdır.");
            i.RuleFor(x => x.WidthMm).GreaterThan(0).WithMessage("Genişlik sıfırdan büyük olmalıdır.");
            i.RuleFor(x => x.HeightMm).GreaterThan(0).WithMessage("Yükseklik sıfırdan büyük olmalıdır.");
            i.RuleFor(x => x.Quantity).GreaterThan(0).WithMessage("Adet en az 1 olmalıdır.")
                .LessThanOrEqualTo(500).WithMessage("Adet 500'ü aşamaz.");
            i.RuleFor(x => x.WeightKg).GreaterThanOrEqualTo(0).WithMessage("Ağırlık negatif olamaz.");
            i.RuleFor(x => x.MaxStackWeightOnTopKg).GreaterThanOrEqualTo(0)
                .When(x => x.MaxStackWeightOnTopKg is not null)
                .WithMessage("Üstüne binebilecek ağırlık negatif olamaz.");
            i.RuleFor(x => x.MaxStackCount).InclusiveBetween(1, 50)
                .When(x => x.MaxStackCount is not null)
                .WithMessage("Kat sınırı 1 ile 50 arasında olmalıdır.");
            i.RuleFor(x => x.Group).MaximumLength(64).WithMessage("Grup adı en fazla 64 karakter olabilir.");
            i.RuleFor(x => x.DeliverySequence).InclusiveBetween(1, 99)
                .When(x => x.DeliverySequence is not null)
                .WithMessage("Durak sırası 1 ile 99 arasında olmalıdır.");
        });
    }
}

internal sealed class CreateManualLoadPlanHandler(IApplicationDbContext db, IBinPackingEngine engine)
    : IRequestHandler<CreateManualLoadPlanCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(CreateManualLoadPlanCommand request, CancellationToken cancellationToken)
    {
        var items = LoadPlanBuilder.FromManual(request.Items);

        return await LoadPlanBuilder.BuildAndSaveAsync(
            db, engine, request.VehicleId, request.Name, LoadPlanSource.Manual, null,
            items, request.Notes, request.Options, cancellationToken, request.Palletizing);
    }
}

// ── 2) Siparişten plan ───────────────────────────────────────────────────────

/// <summary>Bir siparişin kolilerini araca yerleştirir.</summary>
public sealed record CreateLoadPlanFromOrderCommand(
    Guid OrderId, Guid VehicleId, PackingOptions? Options = null, PalletizingOptions? Palletizing = null)
    : IRequest<Guid?>;

internal sealed class CreateLoadPlanFromOrderHandler(IApplicationDbContext db, IBinPackingEngine engine)
    : IRequestHandler<CreateLoadPlanFromOrderCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(CreateLoadPlanFromOrderCommand request, CancellationToken cancellationToken)
    {
        if (await LoadPlanBuilder.ReadOrderAsync(db, request.OrderId, cancellationToken) is not { } order)
            return null;

        return await LoadPlanBuilder.BuildAndSaveAsync(
            db, engine, request.VehicleId, $"Sipariş {order.PublicId}",
            LoadPlanSource.Order, request.OrderId, order.Items, null, request.Options, cancellationToken,
            request.Palletizing);
    }
}

// ── 3) Sefer planından (manifest) plan ───────────────────────────────────────

/// <summary>Bir sefer planındaki siparişlerin kolilerini tek araca yerleştirir.</summary>
/// <param name="Orders">Plana alınacak siparişler ve teslim sıraları; boşsa hepsi, seferdeki sırayla.</param>
public sealed record CreateLoadPlanFromManifestCommand(
    Guid ManifestId, Guid? VehicleId = null, PackingOptions? Options = null,
    PalletizingOptions? Palletizing = null, IReadOnlyList<ManifestOrderChoice>? Orders = null) : IRequest<Guid?>;

internal sealed class CreateLoadPlanFromManifestHandler(IApplicationDbContext db, IBinPackingEngine engine)
    : IRequestHandler<CreateLoadPlanFromManifestCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(CreateLoadPlanFromManifestCommand request, CancellationToken cancellationToken)
    {
        if (await LoadPlanBuilder.ReadManifestAsync(db, request.ManifestId, cancellationToken, request.Orders) is not { } manifest)
            return null;

        // Araç seferden gelir; verilmemişse ve sefere araç atanmamışsa plan üretilemez.
        var vehicleId = request.VehicleId ?? manifest.VehicleId;
        if (vehicleId is not { } targetVehicle) return null;

        return await LoadPlanBuilder.BuildAndSaveAsync(
            db, engine, targetVehicle, $"Sefer {manifest.PublicId}",
            LoadPlanSource.Manifest, request.ManifestId, manifest.Items,
            $"{manifest.OrderCount} sipariş", request.Options, cancellationToken, request.Palletizing);
    }
}

// ── Sorgular ─────────────────────────────────────────────────────────────────

public sealed record GetLoadPlansQuery(
    int Page = 1, int PageSize = 20, Guid? VehicleId = null, LoadPlanSource? Source = null)
    : IRequest<PaginatedResult<LoadPlanDto>>;

internal sealed class GetLoadPlansHandler(IApplicationDbContext db)
    : IRequestHandler<GetLoadPlansQuery, PaginatedResult<LoadPlanDto>>
{
    public async ValueTask<PaginatedResult<LoadPlanDto>> Handle(GetLoadPlansQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 100);

        var query = db.LoadPlans.AsNoTracking();
        if (request.VehicleId is { } vehicleId) query = query.Where(p => p.VehicleId == vehicleId);
        if (request.Source is { } source) query = query.Where(p => p.Source == source);

        var ordered = query.OrderByDescending(p => p.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var rows = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);

        return new PaginatedResult<LoadPlanDto>(
            rows.Select(LoadPlanMapper.ToDto).ToList(), total, page, size);
    }
}

public sealed record GetLoadPlanQuery(Guid Id) : IRequest<LoadPlanDetailDto?>;

internal sealed class GetLoadPlanHandler(IApplicationDbContext db) : IRequestHandler<GetLoadPlanQuery, LoadPlanDetailDto?>
{
    public async ValueTask<LoadPlanDetailDto?> Handle(GetLoadPlanQuery request, CancellationToken cancellationToken)
    {
        var plan = await db.LoadPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == request.Id, cancellationToken);
        if (plan is null) return null;

        var items = await db.LoadPlanItems.AsNoTracking()
            .Where(i => i.LoadPlanId == request.Id)
            .OrderBy(i => i.PackingSequence)
            .ToListAsync(cancellationToken);

        return LoadPlanMapper.ToDetail(plan, items);
    }
}

/// <summary>Kaynağa (sipariş/sefer) ait en güncel planı verir — detay ekranlarında kullanılır.</summary>
public sealed record GetLoadPlanForSourceQuery(LoadPlanSource Source, Guid SourceId) : IRequest<LoadPlanDetailDto?>;

internal sealed class GetLoadPlanForSourceHandler(IApplicationDbContext db, ISender sender)
    : IRequestHandler<GetLoadPlanForSourceQuery, LoadPlanDetailDto?>
{
    public async ValueTask<LoadPlanDetailDto?> Handle(GetLoadPlanForSourceQuery request, CancellationToken cancellationToken)
    {
        var newest = await db.LoadPlans.AsNoTracking()
            .Where(p => p.Source == request.Source && p.SourceId == request.SourceId)
            .OrderByDescending(p => p.Created)
            .Select(p => new { p.Id, p.SplitGroupId })
            .FirstOrDefaultAsync(cancellationToken);
        if (newest is null) return null;

        // Bölünmüş yükte ilk aracın planı; ekran diğer araçlara buradan geçer.
        var planId = newest.SplitGroupId is { } group
            ? await db.LoadPlans.AsNoTracking().Where(p => p.SplitGroupId == group)
                .OrderBy(p => p.SplitIndex).Select(p => p.Id).FirstAsync(cancellationToken)
            : newest.Id;

        return await sender.Send(new GetLoadPlanQuery(planId), cancellationToken);
    }
}

// ── Elle yerleştirme (3B görünümden sürükle/döndür) ─────────────────────────

/// <summary>
/// Bir parçayı elle taşır ya da 90° döndürür. Yeni ölçüler mevcut parçanın bir eksen
/// takası olmalıdır — elle düzenleme parçayı büyütüp küçültemez.
/// </summary>
public sealed record UpdateItemPlacementCommand(
    Guid PlanId, Guid ItemId, int X, int Y, int Z, int LengthMm, int WidthMm, int HeightMm)
    : IRequest<UpdateItemPlacementResult?>, IRequiresValidation;

/// <summary>
/// Elle taşıma sonucu. Reddedildiğinde <see cref="Errors"/> nedenleri sayar; kabul edildiğinde
/// <see cref="Plan"/> yeniden hesaplanmış istatistiklerle güncel detayı taşır. LIFO ihlali gibi
/// engellemeyen durumlar <see cref="Warnings"/> ile döner — operatör bilerek çiğneyebilir.
/// </summary>
public sealed record UpdateItemPlacementResult(
    bool Success, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, LoadPlanDetailDto? Plan);

public sealed class UpdateItemPlacementValidator : AbstractValidator<UpdateItemPlacementCommand>
{
    public UpdateItemPlacementValidator()
    {
        // Üst sınır makul bir fiziksel tavandır (100 m); kural denetimleri long ile çalışsa da
        // uç değerlerin daha kaynağında elenmesi hata mesajını netleştirir.
        const int maxMm = 100_000;

        RuleFor(x => x.X).InclusiveBetween(0, maxMm).WithMessage("Konum 0 ile 100.000 mm arasında olmalıdır.");
        RuleFor(x => x.Y).InclusiveBetween(0, maxMm).WithMessage("Konum 0 ile 100.000 mm arasında olmalıdır.");
        RuleFor(x => x.Z).InclusiveBetween(0, maxMm).WithMessage("Konum 0 ile 100.000 mm arasında olmalıdır.");
        RuleFor(x => x.LengthMm).InclusiveBetween(1, maxMm).WithMessage("Uzunluk 1 ile 100.000 mm arasında olmalıdır.");
        RuleFor(x => x.WidthMm).InclusiveBetween(1, maxMm).WithMessage("Genişlik 1 ile 100.000 mm arasında olmalıdır.");
        RuleFor(x => x.HeightMm).InclusiveBetween(1, maxMm).WithMessage("Yükseklik 1 ile 100.000 mm arasında olmalıdır.");
    }
}

internal sealed class UpdateItemPlacementHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateItemPlacementCommand, UpdateItemPlacementResult?>
{
    public async ValueTask<UpdateItemPlacementResult?> Handle(
        UpdateItemPlacementCommand request, CancellationToken cancellationToken)
    {
        var plan = await db.LoadPlans.FirstOrDefaultAsync(p => p.Id == request.PlanId, cancellationToken);
        if (plan is null) return null;

        // Kalemler izlenerek okunur: taşınan satır yerinde güncellenecek.
        var items = await db.LoadPlanItems
            .Where(i => i.LoadPlanId == request.PlanId)
            .OrderBy(i => i.PackingSequence)
            .ToListAsync(cancellationToken);

        var item = items.FirstOrDefault(i => i.Id == request.ItemId);
        if (item is null) return null;
        if (item.IsOnRamp)
            return new(false, ["Kalem rampada — önce kasaya geri alın."], [], null);

        var position = new Position3D(request.X, request.Y, request.Z);
        var dims = new Dimensions3D(request.LengthMm, request.WidthMm, request.HeightMm);

        int[] before = [item.LengthMm, item.WidthMm, item.HeightMm];
        int[] after = [dims.LengthMm, dims.WidthMm, dims.HeightMm];
        Array.Sort(before);
        Array.Sort(after);
        if (!before.SequenceEqual(after))
            return new(false, ["Yeni ölçüler parçanın bir döndürmesi olmalıdır."], [], null);

        // Aks sınırları ve kapı ölçüsü araçtan okunur — plan bunları dondurmuyor; kasa ve azami
        // yük ise plandan (planlama anındaki değer) gelir.
        var vehicle = await db.Vehicles.AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == plan.VehicleId, cancellationToken);

        // Rampadakiler kasada değil: doğrulamada engel sayılmaz.
        var current = items.Where(i => !i.IsOnRamp).Select(LoadPlanMapper.ToPlaced).ToList();

        // Taşıma uygulanmış hâliyle TÜM plan yeniden doğrulanır (bir kutuyu yığının altından
        // çekmek üstündekileri desteksiz bırakabilir); yalnız taşımanın YENİ ürettiği ihlaller
        // engeller — ayrıntı için ManualPlacementValidator'a bakın.
        var validation = ManualPlacementValidator.Validate(new(
            plan.Bay, vehicle?.DoorWidthMm, vehicle?.DoorHeightMm,
            current, item.Id, position, dims, plan.PackingOptions));

        if (validation.Errors.Count > 0)
            return new(false, validation.Errors, validation.Warnings, null);

        item.Reposition(position, dims);
        // Elle konan parça sabitlenir: "Otomatiğe dön" onu yerinde bırakır.
        item.SetPinned(true);

        var saved = await LoadPlanEditing.SaveAsync(
            db, plan, items, LoadPlanEditing.SpecOf(plan, vehicle), validation.Warnings, cancellationToken);

        return new(saved.Success, saved.Errors, saved.Warnings, saved.Plan);
    }
}

public sealed record DeleteLoadPlanCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteLoadPlanHandler(IApplicationDbContext db) : IRequestHandler<DeleteLoadPlanCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteLoadPlanCommand request, CancellationToken cancellationToken)
    {
        var plan = await db.LoadPlans.FirstOrDefaultAsync(p => p.Id == request.Id, cancellationToken);
        if (plan is null) return false;

        db.LoadPlans.Remove(plan);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

/// <summary>Araç gövde şablonları — konsolda araç ölçüsü doldurmak için.</summary>
public sealed record GetCargoBodyPresetsQuery : IRequest<IReadOnlyList<CargoBodyPresetDto>>;

public sealed record CargoBodyPresetDto(
    CargoBodyType Type, string Name, int LengthMm, int WidthMm, int HeightMm,
    int MaxPayloadKg, int MaxFrontAxleLoadKg, int MaxRearAxleLoadKg, int DeckHeightMm = 0);

internal sealed class GetCargoBodyPresetsHandler : IRequestHandler<GetCargoBodyPresetsQuery, IReadOnlyList<CargoBodyPresetDto>>
{
    public ValueTask<IReadOnlyList<CargoBodyPresetDto>> Handle(GetCargoBodyPresetsQuery request, CancellationToken cancellationToken)
    {
        IReadOnlyList<CargoBodyPresetDto> result = CargoBodyPresets.All
            .Select(p => new CargoBodyPresetDto(
                p.Type, p.Name, p.CargoBay.LengthMm, p.CargoBay.WidthMm, p.CargoBay.HeightMm,
                p.MaxPayloadKg, p.MaxFrontAxleLoadKg, p.MaxRearAxleLoadKg, p.DeckHeightMm))
            .ToList();

        return ValueTask.FromResult(result);
    }
}

/// <summary>Araca yük alanı ölçülerini yazar (şablondan veya elle).</summary>
public sealed record SetVehicleCargoBodyCommand(
    Guid VehicleId, CargoBodyType BodyType,
    int? LengthMm = null, int? WidthMm = null, int? HeightMm = null, int? MaxPayloadKg = null,
    int? MaxFrontAxleLoadKg = null, int? MaxRearAxleLoadKg = null,
    int? DoorWidthMm = null, int? DoorHeightMm = null, int? DeckHeightMm = null)
    : IRequest<bool>;

internal sealed class SetVehicleCargoBodyHandler(IApplicationDbContext db)
    : IRequestHandler<SetVehicleCargoBodyCommand, bool>
{
    public async ValueTask<bool> Handle(SetVehicleCargoBodyCommand request, CancellationToken cancellationToken)
    {
        var vehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.Id == request.VehicleId, cancellationToken);
        if (vehicle is null) return false;

        // Ölçü verilmemişse şablon uygulanır; verilmişse elle girilen değerler esas alınır.
        if (request.LengthMm is null || request.WidthMm is null || request.HeightMm is null)
        {
            if (!vehicle.ApplyBodyPreset(request.BodyType)) return false;
        }
        else
        {
            vehicle.SetCargoBody(
                request.BodyType,
                new Dimensions3D(request.LengthMm.Value, request.WidthMm.Value, request.HeightMm.Value),
                request.MaxPayloadKg ?? 0,
                request.MaxFrontAxleLoadKg, request.MaxRearAxleLoadKg,
                request.DoorWidthMm, request.DoorHeightMm, request.DeckHeightMm);
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
