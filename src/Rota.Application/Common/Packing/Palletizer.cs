using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;

namespace Rota.Application.Common.Packing;

/// <summary>Bir palet tipiyle hazırlanmış yük: dolu paletler ve palete sığmayan tek koliler.</summary>
public sealed record PalletizedLoad(
    PalletType Type, IReadOnlyList<PalletLoad> Pallets, IReadOnlyList<CargoItemInput> Loose, int StackTiers)
{
    public int LooseCount => Loose.Sum(i => Math.Max(1, i.Quantity));

    /// <summary>Araca yerleştirilecek birimler: her palet tek kutu, sığmayan koliler kendi hâliyle.</summary>
    public IReadOnlyList<CargoItemInput> ToCargo()
    {
        // Kat sınırı motorda aynı kimlikli kalemler arasında sayılır; bütün paletler bu yüzden
        // tek kimlik taşır ve sonuçta kodlarıyla (Sku) ayrılır.
        var sharedId = Guid.Parse("0c8f6a52-2f0e-4c55-9a7a-5f1f7c1d0a01");
        return
        [
            .. Pallets.Select(p => new CargoItemInput
            {
                Id = sharedId,
                Label = LabelOf(p),
                Sku = p.Code,
                Dimensions = new Dimensions3D(p.LengthMm, p.WidthMm, p.HeightMm),
                WeightKg = p.GrossKg,
                AllowedRotations = AllowedRotations.RotateXY,
                StackingRule = StackTiers > 1 && p.CanCarryPallet ? StackingRule.FragileTopOnly : StackingRule.NotStackable,
                // Üstteki palet alttakinden belirgin ağır olamaz; aynı sınır sonradan elle
                // taşımada da üçüncü katı engeller.
                MaxStackWeightOnTopKg = StackTiers > 1 && p.CanCarryPallet ? Math.Round(p.GrossKg * 1.1, 1) : null,
                MaxStackCount = StackTiers,
                OrderId = p.OrderId,
                DeliverySequence = p.DeliverySequence,
            }),
            .. Loose,
        ];
    }

    public static string LabelOf(PalletLoad pallet) =>
        $"Palet {pallet.Number} · {pallet.Items.Count} koli";
}

/// <summary>Bir palet tipinin bu yük ve araçla sonucu.</summary>
/// <param name="LeftBehindUnits">Araca giremeyen koli sayısı (kalan paletlerin içindekiler dahil).</param>
/// <param name="IsDeep">Sonuç derin aramayla bulundu; değilse hızlı arama tahminidir.</param>
public sealed record PalletChoice(
    PalletizedLoad Load, BinPackingResult Result, int LeftBehindUnits, double LoadingMetres, bool IsDeep);

/// <summary>
/// Kolileri paletlere dizer. Palet küçük bir kasa sayılır ve araç motoru üzerinde aynen koşar;
/// istif kuralları, taban desteği ve ağırlık sınırı bu yüzden palette de aynıdır.
///
/// <para>Aynı koli karışımı yeniden çıktıkça palet yeniden aranmaz, kopyalanır: hem hızlıdır hem
/// depoda birbirinin aynısı paletler dizmek kolaydır.</para>
/// </summary>
public static class Palletizer
{
    /// <summary>Otomatik seçimde derin aramaya kalan palet tipi sayısı.</summary>
    private const int DeepCandidates = 3;

    /// <summary>Bir palet için motora verilen en fazla koli; fazlası zaten sığmaz, yalnız yavaşlatır.</summary>
    private const int MaxCandidateUnits = 160;

    /// <summary>Bu adedin üstünde paletler hızlı aramayla dizilir; aksi hâlde yanıt dakikalara çıkar.</summary>
    private const int DeepUnitLimit = 250;

    /// <summary>Bir paleti kaldırıp yerleştirmenin yük metresi karşılığı (tip seçiminde).</summary>
    private const double HandlingMetresPerPallet = 0.1;

    /// <summary>Üstüne palet konabilmesi için en üst kat, paletin en az bu kadarını kaplamalı.</summary>
    private const double FlatTopShare = 0.7;

    /// <summary>Palet tiplerini bu araçta dener; en iyisi ilk sırada.</summary>
    public static async Task<IReadOnlyList<PalletChoice>> CompareAsync(
        IBinPackingEngine engine, IReadOnlyList<CargoItemInput> items, PalletizingOptions options,
        PackingOptions packing, CargoBaySpec vehicle, CancellationToken cancellationToken)
    {
        IEnumerable<PalletType> types = options.CustomType is { } custom
            ? [custom, .. PalletStandards.All]
            : PalletStandards.All;

        async Task<List<PalletChoice>> Run(IEnumerable<PalletType> candidates, bool quick) =>
            Rank(await Task.WhenAll(candidates.Select(type => Task.Run(
                () => TryAsync(engine, items, type, options, packing, vehicle, quick, cancellationToken),
                cancellationToken))));

        var quickRanked = await Run(types, quick: true);
        var deep = await Run(quickRanked.Take(DeepCandidates).Select(c => c.Load.Type), quick: false);

        return [.. deep, .. quickRanked.Skip(DeepCandidates)];
    }

    /// <summary>Seçili tip (ya da otomatikte en iyi tip) ile paletler ve araca yerleşim.</summary>
    public static async Task<PalletChoice> PlanAsync(
        IBinPackingEngine engine, IReadOnlyList<CargoItemInput> items, PalletizingOptions options,
        PackingOptions packing, CargoBaySpec vehicle, CancellationToken cancellationToken) =>
        options.FixedType is { } type
            ? await TryAsync(engine, items, type, options, packing, vehicle, quick: false, cancellationToken)
            : (await CompareAsync(engine, items, options, packing, vehicle, cancellationToken))[0];

    /// <summary><see cref="PlanAsync"/> sonucunun hızlı tahmini; derin arama yapılmaz.</summary>
    public static async Task<PalletChoice> EstimateAsync(
        IBinPackingEngine engine, IReadOnlyList<CargoItemInput> items, PalletizingOptions options,
        PackingOptions packing, CargoBaySpec vehicle, CancellationToken cancellationToken)
    {
        IEnumerable<PalletType> types = options.FixedType is { } type ? [type] : PalletStandards.All;
        var choices = new List<PalletChoice>();
        foreach (var candidate in types)
            choices.Add(await TryAsync(
                engine, items, candidate, options, packing, vehicle, quick: true, cancellationToken));
        return Rank(choices)[0];
    }

    /// <summary>
    /// Önce geride koli bırakmayan, sonra paletsiz koli bırakmayan, sonra ucuza gelen tip: yük
    /// metresi ve her palet için elleçleme payı birlikte sayılır. Yalnız yük metresine bakılsaydı
    /// birkaç santim için on palet yerine kırk küçük palet önerilirdi.
    /// </summary>
    private static List<PalletChoice> Rank(IEnumerable<PalletChoice> choices) => choices
        .OrderBy(c => c.LeftBehindUnits)
        .ThenBy(c => c.Load.LooseCount)
        .ThenBy(c => Math.Round(c.LoadingMetres + HandlingMetresPerPallet * c.Load.Pallets.Count, 1))
        .ThenBy(c => c.Load.Pallets.Count)
        .ThenBy(c => c.Result.TotalWeightKg)
        .ToList();

    private static async Task<PalletChoice> TryAsync(
        IBinPackingEngine engine, IReadOnlyList<CargoItemInput> items, PalletType type, PalletizingOptions options,
        PackingOptions packing, CargoBaySpec vehicle, bool quick, CancellationToken cancellationToken)
    {
        var load = await BuildAsync(engine, items, type, options, packing, vehicle, quick, cancellationToken);
        var result = await engine.PackAsync(
            new BinPackingRequest(vehicle, load.ToCargo(), Options: packing, Quick: quick), cancellationToken);

        var contents = load.Pallets.ToDictionary(PalletizedLoad.LabelOf, p => p.Items.Count);
        var leftBehind = result.UnplacedItems.Sum(u => contents.GetValueOrDefault(u.Label, 1));
        var metres = PlacementRules.ComputeFloorMetrics(vehicle.Bay, result.PlacedItems)?.LoadingMetres ?? 0;

        return new PalletChoice(load, result, leftBehind, metres, !quick);
    }

    /// <summary>Kolileri verilen palet tipine dizer.</summary>
    public static async Task<PalletizedLoad> BuildAsync(
        IBinPackingEngine engine, IReadOnlyList<CargoItemInput> items, PalletType type, PalletizingOptions options,
        PackingOptions packing, CargoBaySpec vehicle, bool quick, CancellationToken cancellationToken)
    {
        // Yükseklik kasaya ve kapıya da sığmalı; iki kat istifte kasa yüksekliği katlara bölünür.
        var maxHeight = Math.Min(options.MaxHeightMm, vehicle.Bay.HeightMm / options.StackTiers);
        if (vehicle.DoorHeightMm is > 0 and var door) maxHeight = Math.Min(maxHeight, door);
        var loadHeight = maxHeight - type.HeightMm;

        var pallets = new List<PalletLoad>();
        var loose = new List<CargoItemInput>();
        quick |= items.Sum(i => (long)Math.Max(1, i.Quantity)) > DeepUnitLimit;

        foreach (var group in GroupBySharing(items, options.Sharing))
        {
            if (loadHeight <= 0)
            {
                loose.AddRange(group);
                continue;
            }

            await FillGroupAsync(
                engine, group, type, options, packing, loadHeight, quick, pallets, loose, cancellationToken);
        }

        return new PalletizedLoad(type, pallets, loose, options.StackTiers);
    }

    private static IEnumerable<List<CargoItemInput>> GroupBySharing(
        IReadOnlyList<CargoItemInput> items, PalletSharing sharing) => items
        .GroupBy(i => sharing switch
        {
            PalletSharing.ByOrder => (i.DeliverySequence, i.OrderId),
            PalletSharing.ByStop => (i.DeliverySequence, null),
            _ => ((int?)null, (Guid?)null),
        })
        .OrderBy(g => g.Key.Item1 ?? 0)
        .Select(g => g.ToList());

    /// <summary>Motor için birbirinin aynısı sayılan koliler; sıradaki birim <see cref="Take"/> ile alınır.</summary>
    private sealed class Kind(CargoItemInput template)
    {
        private readonly Queue<CargoItemInput> _units = new();

        public CargoItemInput Template { get; } = template;
        public int Count => _units.Count;
        public void Add(CargoItemInput unit, int quantity)
        {
            for (var i = 0; i < quantity; i++) _units.Enqueue(unit);
        }

        public CargoItemInput Take() => _units.Dequeue();

        /// <summary>Kalan birimler, kaynak kalemlerine göre yeniden adetli.</summary>
        public IEnumerable<CargoItemInput> Drain()
        {
            foreach (var same in _units.GroupBy(u => u.Id)) yield return same.First() with { Quantity = same.Count() };
            _units.Clear();
        }
    }

    private static async Task FillGroupAsync(
        IBinPackingEngine engine, List<CargoItemInput> group, PalletType type, PalletizingOptions options,
        PackingOptions packing, int loadHeight, bool quick,
        List<PalletLoad> pallets, List<CargoItemInput> loose, CancellationToken cancellationToken)
    {
        // Palet içinde durak sırası yoktur; palet bir bütün olarak indirilir.
        var palletPacking = packing.WithoutDeepSearch() with { Mode = LoadingMode.MaxFill, GapMm = 0 };

        // Küçük koli kenardan taşarsa dengesi bozulur: taşma, en küçük kenarın dörtte birini geçmez.
        var smallest = group.Min(i => Math.Min(i.Dimensions.LengthMm, i.Dimensions.WidthMm));
        var overhang = Math.Min(options.OverhangMm, Math.Max(0, smallest / 4));

        var spec = new CargoBaySpec
        {
            Bay = new Dimensions3D(type.LengthMm + 2 * overhang, type.WidthMm + 2 * overhang, loadHeight),
            MaxPayloadKg = Math.Min(options.MaxLoadKg ?? int.MaxValue, type.MaxLoadKg),
        };

        var kinds = new Dictionary<object, Kind>();
        foreach (var item in group)
        {
            // Kat sınırı kalemin kimliğine bağlıdır; sınırı olan kalemler birleştirilmez.
            var key = (item.Dimensions, item.WeightKg, item.StackingRule, item.AllowedRotations,
                item.MaxStackWeightOnTopKg, item.MaxStackCount, item.MaxStackCount is null ? Guid.Empty : item.Id);
            if (!kinds.TryGetValue(key, out var kind))
                kinds[key] = kind = new Kind(item with { OrderId = null, DeliverySequence = null, ParcelId = null });
            kind.Add(item, Math.Max(1, item.Quantity));
        }

        // Boş palete tek başına sığmayan koli hiçbir palete sığmaz; araca paletsiz gider.
        var usable = new List<Kind>();
        foreach (var kind in kinds.Values)
        {
            var alone = await engine.PackAsync(new BinPackingRequest(
                spec, [kind.Template with { Quantity = 1 }], Options: palletPacking, Quick: true), cancellationToken);
            if (alone.PlacedItems.Count == 1) usable.Add(kind);
            else loose.AddRange(kind.Drain());
        }

        var byId = usable.ToDictionary(k => k.Template.Id);
        while (usable.Any(k => k.Count > 0))
        {
            var result = await engine.PackAsync(new BinPackingRequest(
                spec, Candidates(usable, spec), Options: palletPacking, Quick: quick), cancellationToken);

            // Tek tür koliyle kurulan düzenli desen daha çok yük alıyorsa o kullanılır.
            var placed = usable.Where(k => k.Count > 0)
                .Select(k => PalletPattern.Fill(k.Template, k.Count, spec))
                .Append(result.PlacedItems)
                .Aggregate((a, b) => VolumeOf(b) >= VolumeOf(a) ? b : a);

            // Her tür tek başına sığdığı için en az bir koli mutlaka yerleşir; yine de sonsuz
            // döngüye karşı kalanlar paletsiz bırakılır.
            if (placed.Count == 0)
            {
                foreach (var kind in usable) loose.AddRange(kind.Drain());
                return;
            }

            var used = placed.GroupBy(p => p.CargoItemId).ToDictionary(g => g.Key, g => g.Count());
            var copies = used.Min(u => byId[u.Key].Count / u.Value);
            for (var copy = 0; copy < copies; copy++)
                pallets.Add(ToPallet(
                    pallets.Count + 1, type, spec, placed, id => byId[id].Take()));
        }
    }

    private static double VolumeOf(IReadOnlyList<PlacedItem> placed) =>
        placed.Sum(p => (double)p.OrientedDimensions.VolumeMm3);

    /// <summary>
    /// Sıradaki palet için aday koliler: büyükten küçüğe, palet hacminin iki katı kadar; boşlukları
    /// doldurmak için en küçüklerden de bir miktar.
    /// </summary>
    private static List<CargoItemInput> Candidates(List<Kind> kinds, CargoBaySpec spec)
    {
        var ordered = kinds.Where(k => k.Count > 0)
            .OrderByDescending(k => k.Template.Dimensions.VolumeMm3)
            .ThenByDescending(k => k.Template.WeightKg)
            .ToList();
        var taken = new Dictionary<Guid, int>();

        void Take(IEnumerable<Kind> source, double volumeBudget, int unitBudget)
        {
            foreach (var kind in source)
            {
                if (volumeBudget <= 0 || unitBudget <= 0) return;
                var already = taken.GetValueOrDefault(kind.Template.Id);
                var wanted = (int)Math.Min(
                    Math.Min(kind.Count - already, unitBudget),
                    Math.Ceiling(volumeBudget / kind.Template.Dimensions.VolumeMm3));
                if (wanted <= 0) continue;
                taken[kind.Template.Id] = already + wanted;
                volumeBudget -= (double)wanted * kind.Template.Dimensions.VolumeMm3;
                unitBudget -= wanted;
            }
        }

        Take(ordered, 2.0 * spec.Bay.VolumeMm3, MaxCandidateUnits * 3 / 4);
        Take(Enumerable.Reverse(ordered), 0.5 * spec.Bay.VolumeMm3, MaxCandidateUnits / 4);

        return ordered.Where(k => taken.ContainsKey(k.Template.Id))
            .Select(k => k.Template with { Quantity = taken[k.Template.Id] }).ToList();
    }

    private static PalletLoad ToPallet(
        int number, PalletType type, CargoBaySpec spec, IReadOnlyList<PlacedItem> placed, Func<Guid, CargoItemInput> take)
    {
        int minX = placed.Min(p => p.Position.X), maxX = placed.Max(p => p.Position.X + p.OrientedDimensions.LengthMm);
        int minY = placed.Min(p => p.Position.Y), maxY = placed.Max(p => p.Position.Y + p.OrientedDimensions.WidthMm);
        var top = placed.Max(p => p.Position.Z + p.OrientedDimensions.HeightMm);

        // Yük paletin ortasına alınır; dış ölçü paletin ve yükün büyük olanıdır.
        var length = Math.Max(type.LengthMm, maxX - minX);
        var width = Math.Max(type.WidthMm, maxY - minY);
        var shiftX = (length - (maxX - minX)) / 2 - minX;
        var shiftY = (width - (maxY - minY)) / 2 - minY;

        var items = placed.OrderBy(p => p.PackingSequence).Select(p =>
        {
            var unit = take(p.CargoItemId);
            return new PalletItem(
                unit.Label, unit.Sku, unit.ParcelId, unit.OrderId, unit.DeliverySequence,
                p.Position.X + shiftX, p.Position.Y + shiftY, p.Position.Z + type.HeightMm,
                p.OrientedDimensions.LengthMm, p.OrientedDimensions.WidthMm, p.OrientedDimensions.HeightMm, p.WeightKg)
            {
                SourceId = unit.Id,
            };
        }).ToList();

        var topItems = placed.Where(p => p.Position.Z + p.OrientedDimensions.HeightMm == top).ToList();
        var flatArea = topItems.Sum(p => (double)p.OrientedDimensions.LengthMm * p.OrientedDimensions.WidthMm);
        var canCarry = flatArea >= FlatTopShare * type.LengthMm * type.WidthMm
                       && topItems.All(p => p.StackingRule == StackingRule.Stackable)
                       && placed.All(p => p.StackingRule != StackingRule.FragileTopOnly);

        var loadKg = Math.Round(placed.Sum(p => p.WeightKg), 1);
        var orders = items.Select(i => i.OrderId).Distinct().ToList();

        return new PalletLoad(
            number, type, length, width, top + type.HeightMm,
            loadKg, Math.Round(loadKg + type.TareKg, 1),
            Math.Round(placed.Sum(p => (double)p.OrientedDimensions.VolumeMm3)
                       / ((double)type.LengthMm * type.WidthMm * spec.Bay.HeightMm) * 100, 1),
            canCarry, orders.Count == 1 ? orders[0] : null, items.Min(i => i.DeliverySequence), items);
    }
}
