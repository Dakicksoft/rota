using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Domain.Packing;

namespace Rota.Infrastructure.Packing;

/// <summary>
/// 3B yük yerleştirme — <b>extreme-point sezgiseli</b> (Crainic, Perboli & Tadei, 2008).
/// Her parça, uç noktalar (extreme points) arasından tarama sırasındaki ilk uygun noktaya
/// yerleştirilir. Her adımda çakışma, kasa taşması, <b>ağırlık limiti</b>, <b>kapı açıklığı</b>,
/// taban desteği, <b>istifleme kuralları</b> ve <b>teslim sırası erişilebilirliği</b> denetlenir.
///
/// <para>Tek bir sıralama ve tarama çoğu yükte yeterli değildir: motor birkaç sabit varyasyonu
/// (4 sıralama ölçütü × zemin/şerit/duvar taraması) dener ve en iyisini seçer. Varyasyonlar ve
/// seçim sabittir — aynı girdi her zaman aynı planı verir.</para>
///
/// <para>Daha sıkı yerleşim için <see cref="SimulatedAnnealingBinPackingEngine"/> bu motorun
/// <see cref="PackOrdered"/> yöntemini, birim sırasını arama uzayı alarak çağırır.</para>
/// </summary>
public sealed class ExtremePointBinPackingEngine : IBinPackingEngine
{
    /// <summary>
    /// Uç noktaların tarama sırası.
    /// <c>Floor</c>: önce alçak (Z), sonra derin (X), sonra sol (Y) — kasa katman katman, her
    /// katman burundan kapıya sıra sıra dolar (önce bir sıranın eni, sonra sonraki sıra).
    /// <c>Lane</c>: önce alçak (Z), sonra sol (Y), sonra derin (X) — katman şerit şerit, kasa
    /// boyunca dolar; uzun ve karışık ölçülü yüklerde bazen daha sıkı oturur.
    /// <c>Wall</c>: önce derin (X), sonra alçak (Z), sonra sol (Y) — burundan kapıya dik duvar
    /// örülür; duraklar kasada ardışık bloklar oluşturduğu için çok duraklı planda belirleyicidir.
    /// </summary>
    internal enum ScanMode { Floor, Lane, Wall }

    internal static readonly ScanMode[] ScanModes = [ScanMode.Floor, ScanMode.Lane, ScanMode.Wall];

    /// <summary>Aynı teslim grubu içindeki ikincil sıralama ölçütleri (büyükten küçüğe).</summary>
    private static readonly Func<CargoItemInput, double>[][] SortKeys =
    [
        [i => i.Dimensions.VolumeMm3, i => i.WeightKg],
        [i => (double)i.Dimensions.LengthMm * i.Dimensions.WidthMm, i => i.Dimensions.HeightMm],
        [i => i.Dimensions.HeightMm, i => (double)i.Dimensions.LengthMm * i.Dimensions.WidthMm],
        [i => i.WeightKg, i => i.Dimensions.VolumeMm3],
    ];

    /// <summary>
    /// Bu birim sayısının üstünde yalnız ilk sıralama denenir: her geçiş birim sayısında
    /// yaklaşık karesel çalışır, çok büyük yüklerde sekiz geçiş yanıt süresini bozar.
    /// </summary>
    private const int FullVariantUnitLimit = 400;

    public Task<BinPackingResult> PackAsync(BinPackingRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(PackBest(request, cancellationToken).Result);

    /// <summary>İstekteki seçenekler, izin verilen aralığa çekilmiş hâliyle.</summary>
    internal static PackingOptions OptionsOf(BinPackingRequest request) =>
        (request.Options ?? PackingOptions.Default).Normalized();

    /// <summary>Bir varyasyonun sonucu ve onu yeniden üretmek için gerekenler.</summary>
    internal readonly record struct Variant(
        BinPackingResult Result, IReadOnlyList<CargoItemInput> Units, ScanMode Scan, bool EnforceRoute, double Score);

    /// <summary>
    /// Bütün varyasyonları dener, en iyisini döner.
    ///
    /// <para>Durak sırası uygulanan kiplerde varyasyonlar önce kurala uyarak denenir. Esnek kipte
    /// bu her şeyi sığdıramazsa kuralsız varyasyonlar da denenir; puan her bozulan teslim için
    /// düşer, böylece sırayı bozan plan ancak daha çok parça alıyorsa, alıyorsa da en az bozanı
    /// seçilir. "En yüksek doluluk" kipinde durak grupları yalnız bir sıralama sezgiseli olarak
    /// kalır (bu yükte iyi bir başlangıçtır) ve grupsuz sıralamalar da denenir.</para>
    /// </summary>
    internal Variant PackBest(BinPackingRequest request, CancellationToken cancellationToken) =>
        PackBestPerScan(request, cancellationToken)[0];

    /// <summary>
    /// <see cref="PackBest"/> ile aynı arama; her tarama kipinin en iyi varyasyonunu, en iyiden
    /// kötüye döner. Tavlama aramalarını farklı başlangıçlardan başlatmak için kullanır.
    /// </summary>
    internal IReadOnlyList<Variant> PackBestPerScan(BinPackingRequest request, CancellationToken cancellationToken)
    {
        var options = OptionsOf(request);
        var units = Expand(request.Items);
        var keys = units.Count > FullVariantUnitLimit ? SortKeys[..1] : SortKeys;

        Variant? best = null;
        var bestPerScan = new Dictionary<ScanMode, Variant>();

        void Try(bool groupByStop, bool enforceRoute)
        {
            foreach (var key in keys)
            {
                var ordered = Order(units, key, options.Mode, groupByStop);
                foreach (var scan in ScanModes)
                {
                    var result = PackOrdered(
                        request.Vehicle, ordered, scan, request.Stacking, options, enforceRoute, cancellationToken,
                        request.Fixed);
                    var score = Score(result, request.Vehicle, options, enforceRoute);
                    var variant = new Variant(result, ordered, scan, enforceRoute, score);
                    // Eşitlikte önce denenen kalır — seçim sabittir.
                    if (best is null || score > best.Value.Score) best = variant;
                    if (!bestPerScan.TryGetValue(scan, out var scanBest) || score > scanBest.Score)
                        bestPerScan[scan] = variant;
                }
            }
        }

        if (options.EnforcesRoute)
        {
            Try(groupByStop: true, enforceRoute: true);

            if (options.RouteStrictness == RouteStrictness.Soft && best!.Value.Result.UnplacedItems.Count > 0)
            {
                Try(groupByStop: true, enforceRoute: false);
                Try(groupByStop: false, enforceRoute: false);
            }
        }
        else
        {
            Try(groupByStop: true, enforceRoute: false);
            Try(groupByStop: false, enforceRoute: false);
        }

        // Genel en iyi ilk sırada; kalan taramalar puana göre (eşitlikte tarama sırasıyla).
        return [best!.Value, .. ScanModes
            .Where(bestPerScan.ContainsKey)
            .Select(s => bestPerScan[s])
            .Where(v => !v.Equals(best.Value))
            .OrderByDescending(v => v.Score)];
    }

    /// <summary>
    /// Varyasyon puanı. Kural uygulanmadan üretilmiş bir plan, durak sırası istenen kipte her
    /// bozulan teslim için cezalanır: bir parçayı sığdırmaktan azdır, hacimdeki küçük farktan çoktur.
    /// </summary>
    internal static double Score(
        BinPackingResult result, CargoBaySpec spec, PackingOptions options, bool enforceRoute) =>
        PackingScore.Of(result)
        - (options.EnforcesRoute && !enforceRoute
            ? BlockedDeliveryPenalty * PlacementRules.CountBlockedDeliveries(result.PlacedItems)
            : 0)
        - TipRiskPenalty * PlacementRules.CountTipRisks(spec.Bay, result.PlacedItems, options.GapMm)
        - CompactnessWeight * UsedLengthShare(spec, result);

    /// <summary>
    /// Kullanılan boy: diğer her şey eşitken kısa yük tercih edilir — taşıyıcı yük metresiyle
    /// fiyatlar, kapıda kalan boş kasa ek yük alabilir. Aks dengesinin (5 puan) altında kalır:
    /// aks sınırı yükü kasaya yaymayı gerektiriyorsa yayılmış plan yine kazanır.
    /// </summary>
    private const double CompactnessWeight = 3;

    private static double UsedLengthShare(CargoBaySpec spec, BinPackingResult result) =>
        result.PlacedItems.Count == 0 || spec.Bay.LengthMm <= 0
            ? 0
            : (double)result.PlacedItems.Max(p => p.Position.X + p.OrientedDimensions.LengthMm) / spec.Bay.LengthMm;

    private const double BlockedDeliveryPenalty = 100;

    /// <summary>Serbest duran narin parça: bir parçayı sığdırmaktan az, birkaç puan hacimden çok.</summary>
    private const double TipRiskPenalty = 10;

    /// <summary>Adetli kalemleri tek tek birimlere açar.</summary>
    internal static List<CargoItemInput> Expand(IReadOnlyList<CargoItemInput> items) =>
        items.SelectMany(item => Enumerable.Range(0, Math.Max(1, item.Quantity)).Select(_ => item)).ToList();

    /// <summary>
    /// Yükleme sırası önce <b>teslim sırasına</b> bakar: en geç teslim edilecek yük ilk yüklenir
    /// (kasanın içine gider), ilk teslim edilecek en son yüklenir (kapıya yakın kalır) — LIFO.
    /// Teslim sırası verilmemişse bu ayrım yoktur. Sipariş bloğu kipinde aynı durağın içinde
    /// her siparişin yükleri art arda gelir. Grup içinde verilen ölçütler büyükten küçüğe.
    /// </summary>
    private static List<CargoItemInput> Order(
        List<CargoItemInput> units, Func<CargoItemInput, double>[] key, LoadingMode mode, bool groupByStop)
    {
        var bySequence = units.OrderByDescending(i => groupByStop ? i.DeliverySequence ?? 0 : 0);
        var grouped = mode == LoadingMode.OrderBlocks
            ? bySequence.ThenBy(i => i.OrderId ?? Guid.Empty)
            : bySequence;

        return grouped.ThenByDescending(key[0]).ThenByDescending(key[1]).ToList();
    }

    /// <summary>
    /// Sıra araması bu anahtarı bozmaz: aynı anahtarlı birimler kendi aralarında yer değiştirir.
    /// Sipariş bloğu kipinde sipariş de anahtara girer, bloklar dağılmaz.
    /// </summary>
    internal static (int?, Guid?) GroupKey(CargoItemInput unit, LoadingMode mode, bool enforceRoute) =>
        (enforceRoute ? unit.DeliverySequence : null, mode == LoadingMode.OrderBlocks ? unit.OrderId : null);

    /// <summary>
    /// Birimleri <b>verilen sırayla</b> yerleştirir — yeniden sıralamaz. Tavlama katmanı arama
    /// uzayını bu sıra üzerinden kurar.
    /// </summary>
    internal BinPackingResult PackOrdered(
        CargoBaySpec spec, IReadOnlyList<CargoItemInput> units, ScanMode scan, StackingPolicy? policy,
        PackingOptions options, bool enforceRoute, CancellationToken cancellationToken,
        IReadOnlyList<PlacedItem>? fixedItems = null)
    {
        policy ??= StackingPolicy.Default;
        var bay = spec.Bay;

        var extremePoints = new List<Position3D> { new(0, 0, 0) };
        var placed = new List<PlacedItem>();
        var unplaced = new List<UnplacedItem>();
        double totalWeightKg = 0;

        // Sabit parçalar kasada zaten duruyor: önce onlar konur, köşe noktaları onlardan türetilir.
        // Yükleme sırası sabitlerin kendi sırasıyla başlar; motorun parçaları onların ardından gelir.
        var hasFixed = fixedItems is { Count: > 0 };
        if (hasFixed)
        {
            foreach (var item in fixedItems!.OrderBy(f => f.PackingSequence))
            {
                var pinned = item with { PackingSequence = placed.Count };
                placed.Add(pinned);
                totalWeightKg += pinned.WeightKg;
                UpdateExtremePoints(extremePoints, pinned, bay, options.GapMm);
            }
        }

        foreach (var item in units)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!item.Dimensions.IsValid)
            {
                unplaced.Add(new UnplacedItem(item.Id, item.Label, "Ölçü bilgisi eksik veya geçersiz."));
                continue;
            }

            // Kapıdan geçemeyen parça kasaya hiç giremez — yerleştirmeyi denemeye gerek yok.
            if (!FitsThroughDoor(item, spec))
            {
                unplaced.Add(new UnplacedItem(item.Id, item.Label, "Parça kapı açıklığından geçmiyor."));
                continue;
            }

            // Azami yük aşılıyorsa parça alınmaz.
            if (spec.MaxPayloadKg > 0 && totalWeightKg + item.WeightKg > spec.MaxPayloadKg)
            {
                unplaced.Add(new UnplacedItem(item.Id, item.Label,
                    $"Azami yük aşılıyor ({spec.MaxPayloadKg} kg)."));
                continue;
            }

            if (!TryPlaceItem(item, spec, extremePoints, placed, scan, policy, options, enforceRoute,
                    out var placement))
            {
                unplaced.Add(new UnplacedItem(item.Id, item.Label, "Kasada uygun boşluk kalmadı."));
                continue;
            }

            placed.Add(placement!);
            totalWeightKg += item.WeightKg;
            UpdateExtremePoints(extremePoints, placement!, bay, options.GapMm);
        }

        // Sol duvara dizilmiş tek sıraları ortala — yanal denge. Sabit parça varken ortalama
        // yapılmaz: dilimi kaydırmak, kullanıcının elle koyduğu kutuyu da kaydırmak olurdu.
        // Burna yığılan kısa ve ağır yük ön mesnedi aşıyorsa blok dağıtılmaz, bütün olarak geri çekilir.
        var final = hasFixed
            ? placed
            : AxleLoads.ShiftIntoLimits(spec, PlacementRules.CenterSlicesLaterally(bay, placed, options.GapMm));

        var (volumePct, weightPct) = PlacementRules.ComputeUtilization(spec, final, totalWeightKg);
        var (frontKg, rearKg, axleOk) = PlacementRules.ComputeAxleBalance(spec, final);
        var centre = PlacementRules.ComputeCentreOfGravity(spec, final, totalWeightKg);

        return new BinPackingResult(
            final, unplaced, volumePct, weightPct, Math.Round(totalWeightKg, 1),
            axleOk, frontKg, rearKg, centre);
    }

    /// <summary>Parça, izin verilen yönlerden biriyle kapıdan geçebiliyor mu?</summary>
    private static bool FitsThroughDoor(CargoItemInput item, CargoBaySpec spec) =>
        GetOrientations(item).Any(d => PlacementRules.PassesDoor(d, spec.DoorWidthMm, spec.DoorHeightMm));

    /// <summary>
    /// Yerleştirmede denenecek yönlendirmeler. <see cref="CargoBaySpec.RequireDoorCompatibleOrientation"/>
    /// açıkken yalnızca kapıdan geçebilen yönler kullanılır — parça kasaya nasıl girdiyse öyle
    /// kalır, yükleme ekibinin dolu kasada parçayı çevirmesi beklenmez.
    /// </summary>
    private static IEnumerable<Dimensions3D> GetPlaceableOrientations(CargoItemInput item, CargoBaySpec spec)
    {
        var orientations = GetOrientations(item);
        if (!spec.RequireDoorCompatibleOrientation) return orientations;

        var doorCompatible = orientations
            .Where(d => PlacementRules.PassesDoor(d, spec.DoorWidthMm, spec.DoorHeightMm))
            .ToList();

        // Kapı ölçüsü tanımlı değilse hepsi geçer; tanımlıysa ve hiçbiri geçmiyorsa parça
        // zaten daha önce elenmiştir.
        return doorCompatible.Count > 0 ? doorCompatible : orientations;
    }

    private static bool TryPlaceItem(
        CargoItemInput item, CargoBaySpec spec, List<Position3D> extremePoints,
        List<PlacedItem> alreadyPlaced, ScanMode scan, StackingPolicy policy, PackingOptions options,
        bool enforceRoute, out PlacedItem? result)
    {
        var bay = spec.Bay;
        var points = scan switch
        {
            ScanMode.Wall => extremePoints.OrderBy(p => p.X).ThenBy(p => p.Z).ThenBy(p => p.Y).ToList(),
            ScanMode.Lane => extremePoints.OrderBy(p => p.Z).ThenBy(p => p.Y).ThenBy(p => p.X).ToList(),
            _ => extremePoints.OrderBy(p => p.Z).ThenBy(p => p.X).ThenBy(p => p.Y).ToList(),
        };

        // MustBeOnTop parçalar başka bir şeyin üstüne konabilir ama üstlerine bir şey konamaz;
        // bu ikinci kısım aşağıdaki kural denetiminde, sonraki parçalar için uygulanır.
        foreach (var orientation in GetPlaceableOrientations(item, spec))
        {
            foreach (var point in points)
            {
                if (!PlacementRules.FitsWithinBay(point, orientation, bay)) continue;
                if (PlacementRules.Overlaps(point, orientation, alreadyPlaced, options.GapMm)) continue;
                if (!PlacementRules.HasSupport(point, orientation, alreadyPlaced, options.MinSupportRatio)) continue;
                if (!PlacementRules.RespectsStackingRules(
                        point, orientation, item.WeightKg, alreadyPlaced, policy, item.Id, item.MaxStackCount)) continue;
                // Sarkan bir kutunun altına sokulan parçanın KENDİ kuralı da korunur: tepesi tam
                // mevcut bir kutunun tabanına denk gelen NotStackable/kırılgan parça o boşluğa giremez.
                if (!PlacementRules.RespectsStackingRulesAsBase(
                        point, orientation, item.StackingRule, item.MaxStackWeightOnTopKg, alreadyPlaced,
                        item.WeightKg, policy)) continue;
                if (enforceRoute
                    && !PlacementRules.RespectsDeliveryOrder(point, orientation, item.DeliverySequence, alreadyPlaced)) continue;

                result = new PlacedItem(
                    item.Id, item.Label, point, orientation, item.WeightKg,
                    alreadyPlaced.Count, item.ParcelId, item.OrderId, item.Sku,
                    item.StackingRule, item.MaxStackWeightOnTopKg, item.DeliverySequence,
                    item.AllowedRotations);
                return true;
            }
        }

        result = null;
        return false;
    }

    /// <summary>Parçanın izin verdiği eksen-hizalı yönlendirmeler.</summary>
    private static IEnumerable<Dimensions3D> GetOrientations(CargoItemInput item)
    {
        var d = item.Dimensions;
        yield return d;   // varsayılan yön her zaman geçerli

        if (item.AllowedRotations.HasFlag(AllowedRotations.RotateXY))
            yield return d.Swap(Axis.X, Axis.Y);
        if (item.AllowedRotations.HasFlag(AllowedRotations.RotateXZ))
            yield return d.Swap(Axis.X, Axis.Z);
        if (item.AllowedRotations.HasFlag(AllowedRotations.RotateYZ))
            yield return d.Swap(Axis.Y, Axis.Z);
    }

    /// <summary>
    /// Yeni parçanın köşelerinden uç noktalar türetir. Boşluk istenmişse yan yüzlerdeki noktalar
    /// o kadar ötelenir — sonraki parça doğrudan boşluk bırakılmış yere aday olur.
    /// </summary>
    private static void UpdateExtremePoints(List<Position3D> points, PlacedItem placement, Dimensions3D bay, int gapMm)
    {
        var p = placement.Position;
        var d = placement.OrientedDimensions;

        points.Remove(p);
        AddIfValid(points, new Position3D(p.X + d.LengthMm + gapMm, p.Y, p.Z), bay);
        AddIfValid(points, new Position3D(p.X, p.Y + d.WidthMm + gapMm, p.Z), bay);
        AddIfValid(points, new Position3D(p.X, p.Y, p.Z + d.HeightMm), bay);
    }

    private static void AddIfValid(List<Position3D> points, Position3D candidate, Dimensions3D bay)
    {
        if (candidate.X < bay.LengthMm && candidate.Y < bay.WidthMm && candidate.Z < bay.HeightMm
            && !points.Contains(candidate))
            points.Add(candidate);
    }

}
