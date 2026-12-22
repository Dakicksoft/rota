using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Application.Pipeline;
using Rota.Domain.Packing;

namespace Rota.Application.Features.LoadPlans;

/// <summary>Bir aracın ya da kasa şablonunun bu yükle sonucu.</summary>
/// <param name="VehicleId">Filodaki araç; şablon satırında null.</param>
/// <param name="Recommended">Listesinde her şeyi aks sınırı içinde alan en küçük kasa.</param>
public sealed record VehicleFitDto(
    string Name, Guid? VehicleId, CargoBodyType? BodyType,
    int BayLengthMm, int BayWidthMm, int BayHeightMm, int MaxPayloadKg,
    int PlacedCount, int UnplacedCount, double VolumeUtilizationPercent, double WeightUtilizationPercent,
    double LoadingMetres, bool IsAxleBalanceValid, int BlockedDeliveryCount, bool Recommended);

/// <summary>Aynı yükün filodaki araçlarda ve kasa şablonlarında denenmesi.</summary>
public sealed record VehicleComparisonDto(
    int UnitCount, double TotalWeightKg,
    IReadOnlyList<VehicleFitDto> Fleet, IReadOnlyList<VehicleFitDto> Presets);

/// <summary>
/// "Bu yük hangi araca sığar?" — plan kaydetmeden, yükü filodaki ölçülü araçlarda ve bütün kasa
/// şablonlarında dener. Yük serbest kalemlerden, bir siparişten ya da bir sefer planından gelir;
/// tam olarak biri verilmelidir.
/// </summary>
public sealed record CompareVehiclesQuery(
    IReadOnlyList<ManualCargoInput>? Items = null, Guid? OrderId = null, Guid? ManifestId = null,
    PackingOptions? Options = null, PalletizingOptions? Palletizing = null,
    IReadOnlyList<ManifestOrderChoice>? Orders = null)
    : IRequest<VehicleComparisonDto?>, IRequiresValidation;

public sealed class CompareVehiclesValidator : AbstractValidator<CompareVehiclesQuery>
{
    public CompareVehiclesValidator()
    {
        RuleFor(x => x).Must(x => (x.Items is { Count: > 0 } ? 1 : 0) + (x.OrderId is null ? 0 : 1)
                                  + (x.ManifestId is null ? 0 : 1) == 1)
            .WithMessage("Kalem listesi, sipariş ya da sefer planından tam olarak biri verilmelidir.");

        // Her aday için tam bir planlama koşar: yük boyutu serbest planlayıcıdaki sınırların altında
        // tutulur (bkz. CreateManualLoadPlanValidator).
        RuleFor(x => x.Items!).Must(items => items.Count <= 300)
            .When(x => x.Items is not null).WithMessage("En fazla 300 kalem girilebilir.");
        RuleFor(x => x.Items!).Must(items => items.Sum(i => (long)Math.Max(1, i.Quantity)) <= 2_000)
            .When(x => x.Items is not null).WithMessage("Toplam parça adedi 2000'i aşamaz.");
    }
}

internal sealed class CompareVehiclesHandler(IApplicationDbContext db, IBinPackingEngine engine)
    : IRequestHandler<CompareVehiclesQuery, VehicleComparisonDto?>
{
    /// <summary>Denenecek en fazla farklı filo kasası — her biri tam bir planlama koşusudur.</summary>
    private const int MaxFleetSpecs = 30;

    public async ValueTask<VehicleComparisonDto?> Handle(CompareVehiclesQuery request, CancellationToken cancellationToken)
    {
        var items = await LoadPlanBuilder.ReadSourceAsync(
            db, request.Items, request.OrderId, request.ManifestId, cancellationToken, request.Orders);
        if (items is null || items.Count == 0) return null;

        var options = (request.Options ?? PackingOptions.Default).Normalized().WithoutDeepSearch();

        var vehicles = await db.Vehicles.AsNoTracking()
            .Where(v => v.CargoBayLengthMm > 0 && v.CargoBayWidthMm > 0 && v.CargoBayHeightMm > 0)
            .OrderBy(v => v.PlateNumber)
            .Select(v => new
            {
                v.Id, v.PlateNumber, v.Make, v.Model, v.BodyType,
                Length = v.CargoBayLengthMm!.Value, Width = v.CargoBayWidthMm!.Value, Height = v.CargoBayHeightMm!.Value,
                v.MaxPayloadKg, v.MaxFrontAxleLoadKg, v.MaxRearAxleLoadKg, v.DoorWidthMm, v.DoorHeightMm, v.AxleProfile,
            })
            .ToListAsync(cancellationToken);

        var fleet = vehicles
            .Select(v => (
                Name: string.Join(" · ", new[] { v.PlateNumber, $"{v.Make} {v.Model}".Trim() }
                    .Where(s => !string.IsNullOrWhiteSpace(s))),
                VehicleId: (Guid?)v.Id, v.BodyType,
                Spec: new CargoBaySpec
                {
                    Bay = new Dimensions3D(v.Length, v.Width, v.Height),
                    MaxPayloadKg = v.MaxPayloadKg ?? 0,
                    MaxFrontAxleLoadKg = v.MaxFrontAxleLoadKg,
                    MaxRearAxleLoadKg = v.MaxRearAxleLoadKg,
                    Axles = v.AxleProfile,
                    DoorWidthMm = v.DoorWidthMm,
                    DoorHeightMm = v.DoorHeightMm,
                }))
            .ToList();

        var presets = CargoBodyPresets.All
            .Select(p => (
                p.Name, VehicleId: (Guid?)null, BodyType: (CargoBodyType?)p.Type,
                Spec: new CargoBaySpec
                {
                    Bay = p.CargoBay,
                    MaxPayloadKg = p.MaxPayloadKg,
                    MaxFrontAxleLoadKg = p.MaxFrontAxleLoadKg,
                    MaxRearAxleLoadKg = p.MaxRearAxleLoadKg,
                    Axles = p.Axles,
                }))
            .ToList();

        // Aynı kasa özellikli araçlar tek koşu paylaşır; filo büyükse ilk farklı kasalarla sınırlı.
        var specs = fleet.Select(f => f.Spec).Distinct().Take(MaxFleetSpecs)
            .Concat(presets.Select(p => p.Spec)).Distinct().ToList();

        // Motor durumsuzdur; adaylar birbirinden bağımsız koşar.
        var runs = await Task.WhenAll(specs.Select(spec => Task.Run(
            () => PackAsync(spec, items, options, request.Palletizing?.Normalized(), cancellationToken),
            cancellationToken)));
        var results = specs.Zip(runs).ToDictionary(pair => pair.First, pair => pair.Second);

        List<VehicleFitDto> Rows(IEnumerable<(string Name, Guid? VehicleId, CargoBodyType? BodyType, CargoBaySpec Spec)> candidates) =>
            Rank(candidates
                .Where(c => results.ContainsKey(c.Spec))
                .Select(c => ToRow(c.Name, c.VehicleId, c.BodyType, c.Spec, results[c.Spec], options))
                .ToList());

        return new VehicleComparisonDto(
            items.Sum(i => Math.Max(1, i.Quantity)),
            Math.Round(items.Sum(i => i.WeightKg * Math.Max(1, i.Quantity)), 1),
            Rows(fleet), Rows(presets));
    }

    /// <summary>
    /// Paletleme istenmişse önce her kasa için paletler hazırlanır: palet yüksekliği kasaya ve
    /// kapıya göre değişir. Aday çok olduğu için hızlı arama kullanılır.
    /// </summary>
    private async Task<BinPackingResult> PackAsync(
        CargoBaySpec spec, IReadOnlyList<CargoItemInput> items, PackingOptions options,
        PalletizingOptions? palletizing, CancellationToken cancellationToken) => palletizing is null
        ? await engine.PackAsync(new BinPackingRequest(spec, items, Options: options), cancellationToken)
        : (await Palletizer.EstimateAsync(engine, items, palletizing, options, spec, cancellationToken)).Result;

    private static VehicleFitDto ToRow(
        string name, Guid? vehicleId, CargoBodyType? bodyType, CargoBaySpec spec, BinPackingResult result,
        PackingOptions options) => new(
        name, vehicleId, bodyType,
        spec.Bay.LengthMm, spec.Bay.WidthMm, spec.Bay.HeightMm, spec.MaxPayloadKg,
        result.PlacedItems.Count, result.UnplacedItems.Count,
        result.VolumeUtilizationPercent, result.WeightUtilizationPercent,
        PlacementRules.ComputeFloorMetrics(spec.Bay, result.PlacedItems)?.LoadingMetres ?? 0,
        result.IsAxleBalanceValid,
        options.EnforcesRoute ? PlacementRules.CountBlockedDeliveries(result.PlacedItems) : 0,
        Recommended: false);

    /// <summary>
    /// Her şeyi alan araçlar önce, küçükten büyüğe (fazla kasa boş taşınan hacimdir); sonra en az
    /// parça bırakanlar. Her şeyi aks sınırı içinde alan ilk araç önerilir.
    /// </summary>
    private static List<VehicleFitDto> Rank(List<VehicleFitDto> rows)
    {
        var ranked = rows
            .OrderBy(r => r.UnplacedCount)
            .ThenBy(r => (long)r.BayLengthMm * r.BayWidthMm * r.BayHeightMm)
            .ThenBy(r => r.Name, StringComparer.Ordinal)
            .ToList();

        var recommended = ranked.FindIndex(r => r.UnplacedCount == 0 && r.IsAxleBalanceValid);
        if (recommended >= 0) ranked[recommended] = ranked[recommended] with { Recommended = true };

        return ranked;
    }
}
