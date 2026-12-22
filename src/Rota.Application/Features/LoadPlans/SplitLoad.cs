using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Application.Features.LoadPlans;

/// <summary>Bölünmüş yükün bir aracı.</summary>
public sealed record SplitPlanDto(
    Guid PlanId, int Index, string VehicleName, string? PlateNumber, int ItemCount,
    double VolumeUtilizationPercent, double WeightUtilizationPercent, double TotalWeightKg,
    int UnplacedCount, DateTime? LoadingCompletedAt);

/// <summary>Yükü araçlara bölmenin sonucu.</summary>
/// <param name="LeftBehindCount">Hiçbir araca girmeyen parça; son aracın planında nedenleriyle durur.</param>
public sealed record SplitLoadResult(IReadOnlyList<SplitPlanDto> Plans, int LeftBehindCount);

/// <summary>
/// Yükü gerektiği kadar araca böler; her araç için birbirine bağlı ayrı bir plan kaydeder.
/// </summary>
/// <param name="VehicleIds">Kullanılabilecek araçlar; boşsa yük alanı tanımlı bütün filo.</param>
/// <param name="KeepOrdersTogether">
/// Bir siparişin yükü mümkünse tek araçta kalır. Hiçbir araca tek başına sığmayan sipariş yine bölünür.
/// </param>
public sealed record SplitLoadCommand(
    string? Name = null, IReadOnlyList<ManualCargoInput>? Items = null, Guid? OrderId = null, Guid? ManifestId = null,
    IReadOnlyList<ManifestOrderChoice>? Orders = null, IReadOnlyList<Guid>? VehicleIds = null,
    bool KeepOrdersTogether = true, PackingOptions? Options = null, PalletizingOptions? Palletizing = null)
    : IRequest<SplitLoadResult?>, IRequiresValidation;

public sealed class SplitLoadValidator : AbstractValidator<SplitLoadCommand>
{
    public SplitLoadValidator()
    {
        RuleFor(x => x).Must(x => (x.Items is { Count: > 0 } ? 1 : 0) + (x.OrderId is null ? 0 : 1)
                                  + (x.ManifestId is null ? 0 : 1) == 1)
            .WithMessage("Kalem listesi, sipariş ya da sefer planından tam olarak biri verilmelidir.");
        RuleFor(x => x.Name).MaximumLength(200);
        RuleFor(x => x.VehicleIds!).Must(v => v.Count <= SplitLoadHandler.MaxCandidates)
            .When(x => x.VehicleIds is not null)
            .WithMessage($"En fazla {SplitLoadHandler.MaxCandidates} araç seçilebilir.");
        // Kalem kuralları serbest planla aynıdır; tek yerde durur.
        RuleFor(x => x.Items!).Custom((items, context) =>
        {
            var command = new CreateManualLoadPlanCommand(Guid.NewGuid(), "-", items);
            foreach (var error in new CreateManualLoadPlanValidator().Validate(command).Errors)
                context.AddFailure(error.ErrorMessage);
        }).When(x => x.Items is { Count: > 0 });
    }
}

internal sealed class SplitLoadHandler(IApplicationDbContext db, IBinPackingEngine engine)
    : IRequestHandler<SplitLoadCommand, SplitLoadResult?>
{
    public const int MaxCandidates = 30;

    /// <summary>Tek yükten en fazla bu kadar araç planı çıkar.</summary>
    private const int MaxVehicles = 12;

    private sealed record Candidate(Vehicle Vehicle, CargoBaySpec Spec);

    /// <summary>Bir aracın doldurulması: yerleşim ve kaynak kalem başına yüklenen adet.</summary>
    private sealed record Round(
        BinPackingResult Result, IReadOnlyList<PalletLoad>? Pallets, IReadOnlyDictionary<Guid, int> Loaded);

    public async ValueTask<SplitLoadResult?> Handle(SplitLoadCommand request, CancellationToken cancellationToken)
    {
        var items = await LoadPlanBuilder.ReadSourceAsync(
            db, request.Items, request.OrderId, request.ManifestId, cancellationToken, request.Orders);
        if (items is null || items.Count == 0) return null;

        var wanted = request.VehicleIds is { Count: > 0 } ids ? ids : null;
        var vehicles = await db.Vehicles.AsNoTracking()
            .Where(v => v.CargoBayLengthMm > 0 && v.CargoBayWidthMm > 0 && v.CargoBayHeightMm > 0
                        && (wanted == null || wanted.Contains(v.Id)))
            .OrderBy(v => v.PlateNumber).ThenBy(v => v.Id).Take(MaxCandidates)
            .ToListAsync(cancellationToken);
        var candidates = vehicles.Select(v => new Candidate(v, LoadPlanBuilder.SpecOf(v, v.CargoBay!.Value))).ToList();

        var options = (request.Options ?? PackingOptions.Default).Normalized();
        var palletizing = request.Palletizing?.Normalized();
        var remaining = items.Select(i => i with { Quantity = Math.Max(1, i.Quantity) }).ToList();
        var rounds = new List<(Vehicle Vehicle, CargoBaySpec Spec, Round Round)>();

        while (remaining.Count > 0 && candidates.Count > 0 && rounds.Count < MaxVehicles)
        {
            if (await PickAsync(candidates, remaining, options, palletizing, cancellationToken) is not { } next) break;

            var round = await FillAsync(next.Spec, remaining, options, palletizing, quick: false, cancellationToken);
            if (request.KeepOrdersTogether)
                round = await KeepOrdersTogetherAsync(next.Spec, remaining, round, options, palletizing, cancellationToken);
            candidates.Remove(next);
            if (round.Loaded.Count == 0) continue;

            rounds.Add((next.Vehicle, next.Spec, round));
            remaining = Subtract(remaining, round.Loaded);
        }

        if (rounds.Count == 0) return null;

        // Geride kalan son aracın planına yazılır ki "ne sığmadı" bir planda görünsün.
        var reasons = rounds[^1].Round.Result.UnplacedItems
            .GroupBy(u => u.CargoItemId).ToDictionary(g => g.Key, g => g.First().Reason);
        var leftBehind = remaining.SelectMany(i => Enumerable.Repeat(new UnplacedItem(
            i.Id, i.Label, reasons.GetValueOrDefault(i.Id, "Araçlarda yer kalmadı.")), i.Quantity)).ToList();

        var (source, sourceId, name) = await SourceAsync(request, cancellationToken);
        var groupId = rounds.Count > 1 ? Guid.CreateVersion7() : (Guid?)null;
        var plans = new List<SplitPlanDto>();

        for (var n = 0; n < rounds.Count; n++)
        {
            var (vehicle, spec, round) = rounds[n];
            var result = round.Result with { UnplacedItems = n == rounds.Count - 1 ? leftBehind : [] };
            var plan = LoadPlanBuilder.AddPlan(
                db, vehicle, spec, rounds.Count > 1 ? $"{name} · araç {n + 1}/{rounds.Count}" : name,
                source, sourceId, null, options, result, round.Pallets);
            if (groupId is { } group) plan.SetSplit(group, n + 1, rounds.Count);

            plans.Add(new SplitPlanDto(
                plan.Id, n + 1, vehicle.Name, vehicle.PlateNumber, result.PlacedItems.Count,
                result.VolumeUtilizationPercent, result.WeightUtilizationPercent, result.TotalWeightKg,
                result.UnplacedItems.Count, null));
        }

        await db.SaveChangesAsync(cancellationToken);
        return new SplitLoadResult(plans, leftBehind.Count);
    }

    private async Task<(LoadPlanSource Source, Guid? SourceId, string Name)> SourceAsync(
        SplitLoadCommand request, CancellationToken cancellationToken)
    {
        if (request.OrderId is { } orderId)
            return (LoadPlanSource.Order, orderId, "Sipariş " + await db.Orders.AsNoTracking()
                .Where(o => o.Id == orderId).Select(o => o.PublicId).FirstAsync(cancellationToken));
        if (request.ManifestId is { } manifestId)
            return (LoadPlanSource.Manifest, manifestId, "Sefer " + await db.Manifests.AsNoTracking()
                .Where(m => m.Id == manifestId).Select(m => m.PublicId).FirstAsync(cancellationToken));
        return (LoadPlanSource.Manual, null, string.IsNullOrWhiteSpace(request.Name) ? "Bölünmüş yük" : request.Name.Trim());
    }

    /// <summary>
    /// Sıradaki araç: kalan yükün hepsini alan en küçük araç; öyle bir araç yoksa en çok yükü alan.
    /// Böylece araç sayısı az, son araç da gereğinden büyük olmaz. Hiçbiri yük alamıyorsa null.
    /// </summary>
    private async Task<Candidate?> PickAsync(
        IReadOnlyList<Candidate> candidates, IReadOnlyList<CargoItemInput> items, PackingOptions options,
        PalletizingOptions? palletizing, CancellationToken cancellationToken)
    {
        // Aynı kasa özellikli araçlar tek koşu paylaşır.
        var specs = candidates.Select(c => c.Spec).Distinct().ToList();
        var runs = await Task.WhenAll(specs.Select(spec => Task.Run(
            () => FillAsync(spec, items, options, palletizing, quick: true, cancellationToken), cancellationToken)));

        double totalVolume = items.Sum(i => (double)i.Dimensions.VolumeMm3 * i.Quantity);
        var totalWeight = items.Sum(i => i.WeightKg * i.Quantity);
        double Share(Round round) => items.Sum(i =>
        {
            var count = round.Loaded.GetValueOrDefault(i.Id);
            return count * (i.Dimensions.VolumeMm3 / totalVolume + (totalWeight > 0 ? i.WeightKg / totalWeight : 0));
        });

        var total = items.Sum(i => i.Quantity);
        var ranked = candidates
            .Select(c => (Candidate: c, Round: runs[specs.IndexOf(c.Spec)]))
            .Where(c => c.Round.Loaded.Count > 0)
            .ToList();

        var whole = ranked.Where(c => c.Round.Loaded.Values.Sum() == total)
            .OrderBy(c => c.Candidate.Spec.Bay.VolumeMm3).Select(c => c.Candidate).FirstOrDefault();
        return whole ?? ranked.OrderByDescending(c => Math.Round(Share(c.Round), 6))
            .ThenBy(c => c.Candidate.Spec.Bay.VolumeMm3).Select(c => c.Candidate).FirstOrDefault();
    }

    /// <summary>
    /// Bu araçta yarım kalan siparişleri sonraki araca bırakıp geri kalanla yeniden doldurur.
    /// Geriye hiç yük kalmıyorsa (sipariş araçtan büyükse) bölünmüş yerleşim korunur.
    /// </summary>
    private async Task<Round> KeepOrdersTogetherAsync(
        CargoBaySpec spec, IReadOnlyList<CargoItemInput> items, Round round, PackingOptions options,
        PalletizingOptions? palletizing, CancellationToken cancellationToken)
    {
        var postponed = new HashSet<Guid>();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var partial = items.Where(i => i.OrderId is not null).GroupBy(i => i.OrderId!.Value)
                .Where(g =>
                {
                    var loaded = g.Sum(i => round.Loaded.GetValueOrDefault(i.Id));
                    return loaded > 0 && loaded < g.Sum(i => i.Quantity);
                })
                .Select(g => g.Key).ToList();
            if (partial.Count == 0) return round;

            postponed.UnionWith(partial);
            var rest = items.Where(i => i.OrderId is not { } order || !postponed.Contains(order)).ToList();
            if (rest.Count == 0) return round;

            var next = await FillAsync(spec, rest, options, palletizing, quick: false, cancellationToken);
            if (next.Loaded.Count == 0) return round;
            round = next;
        }

        return round;
    }

    private async Task<Round> FillAsync(
        CargoBaySpec spec, IReadOnlyList<CargoItemInput> items, PackingOptions options,
        PalletizingOptions? palletizing, bool quick, CancellationToken cancellationToken)
    {
        if (palletizing is null)
        {
            var packed = await engine.PackAsync(
                new BinPackingRequest(spec, items, Options: options, Quick: quick), cancellationToken);
            return new Round(packed, null, packed.PlacedItems.GroupBy(p => p.CargoItemId)
                .ToDictionary(g => g.Key, g => g.Count()));
        }

        var choice = quick
            ? await Palletizer.EstimateAsync(engine, items, palletizing, options, spec, cancellationToken)
            : await Palletizer.PlanAsync(engine, items, palletizing, options, spec, cancellationToken);

        // Araca giremeyen paletin kolileri sonraki araçta yeniden dizilir; bu araçtakiler 1'den numaralanır.
        var byCode = choice.Load.Pallets.ToDictionary(p => p.Code);
        var kept = choice.Result.PlacedItems.Where(p => p.Sku is { } sku && byCode.ContainsKey(sku))
            .Select(p => byCode[p.Sku!]).OrderBy(p => p.Number)
            .Select((pallet, index) => (pallet.Code, Pallet: pallet with { Number = index + 1 }))
            .ToDictionary(p => p.Code, p => p.Pallet);

        var placed = choice.Result.PlacedItems.Select(p =>
            p.Sku is { } sku && kept.TryGetValue(sku, out var pallet)
                ? p with { Sku = pallet.Code, Label = PalletizedLoad.LabelOf(pallet) }
                : p).ToList();

        var loaded = choice.Result.PlacedItems
            .Where(p => p.Sku is null || !byCode.ContainsKey(p.Sku)).Select(p => p.CargoItemId)
            .Concat(kept.Values.SelectMany(p => p.Items).Select(i => i.SourceId))
            .GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());

        return new Round(choice.Result with { PlacedItems = placed }, kept.Values.ToList(), loaded);
    }

    private static List<CargoItemInput> Subtract(
        IReadOnlyList<CargoItemInput> items, IReadOnlyDictionary<Guid, int> loaded) => items
        .Select(i => i with { Quantity = i.Quantity - loaded.GetValueOrDefault(i.Id) })
        .Where(i => i.Quantity > 0).ToList();
}

/// <summary>Bir planın bölündüğü araçlar; plan bölünmüş değilse boş liste.</summary>
public sealed record GetSplitPlansQuery(Guid SplitGroupId) : IRequest<IReadOnlyList<SplitPlanDto>>;

internal sealed class GetSplitPlansHandler(IApplicationDbContext db)
    : IRequestHandler<GetSplitPlansQuery, IReadOnlyList<SplitPlanDto>>
{
    public async ValueTask<IReadOnlyList<SplitPlanDto>> Handle(GetSplitPlansQuery request, CancellationToken cancellationToken) =>
        await db.LoadPlans.AsNoTracking()
            .Where(p => p.SplitGroupId == request.SplitGroupId)
            .OrderBy(p => p.SplitIndex)
            .Select(p => new SplitPlanDto(
                p.Id, p.SplitIndex ?? 1,
                db.Vehicles.Where(v => v.Id == p.VehicleId).Select(v => v.Name).FirstOrDefault() ?? "—",
                db.Vehicles.Where(v => v.Id == p.VehicleId).Select(v => v.PlateNumber).FirstOrDefault(),
                db.LoadPlanItems.Count(i => i.LoadPlanId == p.Id && !i.IsOnRamp),
                p.VolumeUtilizationPercent, p.WeightUtilizationPercent, p.TotalWeightKg,
                p.UnplacedCount, p.LoadingCompletedAt))
            .ToListAsync(cancellationToken);
}
