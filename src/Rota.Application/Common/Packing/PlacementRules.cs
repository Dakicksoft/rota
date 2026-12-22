using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;

namespace Rota.Application.Common.Packing;

/// <summary>
/// Yerleşim geçerlilik kuralları ve plan istatistikleri — <b>tek doğruluk kaynağı</b>.
/// Hem otomatik motor (ExtremePointBinPackingEngine) hem de elle taşıma/döndürme doğrulaması
/// aynı kuralları buradan uygular; iki taraf ayrışırsa ekranda "geçerli" görünen bir yerleşim
/// sunucuda reddedilir (ya da tersi) olurdu.
/// </summary>
public static class PlacementRules
{
    /// <summary>
    /// Bir parçanın taban alanının en az bu oranı altındaki yüzeylerce taşınmalıdır. Gerçek
    /// palet istifinde küçük taşmalar tolere edildiği için %100 aranmaz.
    /// </summary>
    public const double MinimumSupportRatio = 0.9;

    // Toplamlar long ile alınır: API'den gelebilecek uç değerlerde (int'e yakın konum + ölçü)
    // taşan toplam negatife sarar ve "kasaya sığıyor / çakışmıyor" yanılsaması yaratırdı.
    public static bool FitsWithinBay(Position3D pos, Dimensions3D dim, Dimensions3D bay) =>
        pos.X >= 0 && pos.Y >= 0 && pos.Z >= 0 &&
        (long)pos.X + dim.LengthMm <= bay.LengthMm &&
        (long)pos.Y + dim.WidthMm <= bay.WidthMm &&
        (long)pos.Z + dim.HeightMm <= bay.HeightMm;

    /// <summary>
    /// Parça yerleşmiş bir parçayla çakışıyor mu? <paramref name="gapMm"/> verilirse yan yana
    /// (X ve Y) parçalar arasında en az bu kadar boşluk kalmayan konum da çakışma sayılır;
    /// üst üste (Z) duran parçalar arasında boşluk aranmaz.
    /// </summary>
    public static bool Overlaps(Position3D pos, Dimensions3D dim, IReadOnlyList<PlacedItem> placed, int gapMm = 0)
    {
        foreach (var p in placed)
        {
            var separated =
                (long)pos.X + dim.LengthMm + gapMm <= p.Position.X
                || (long)p.Position.X + p.OrientedDimensions.LengthMm + gapMm <= pos.X ||
                (long)pos.Y + dim.WidthMm + gapMm <= p.Position.Y
                || (long)p.Position.Y + p.OrientedDimensions.WidthMm + gapMm <= pos.Y ||
                (long)pos.Z + dim.HeightMm <= p.Position.Z || (long)p.Position.Z + p.OrientedDimensions.HeightMm <= pos.Z;

            if (!separated) return true;
        }

        return false;
    }

    /// <summary>
    /// Bu yönlendirme kapıdan geçer mi? Parça kapıya dik girer: kesiti kasa <b>genişliği</b> ve
    /// <b>yüksekliği</b> eksenlerinden okunur; kapı çerçevesi kare olmadığından parçanın
    /// 90° yatırılmış hâli de denenir. Kapı ölçüsü tanımlı değilse her yön geçer sayılır.
    /// </summary>
    public static bool PassesDoor(Dimensions3D dim, int? doorWidthMm, int? doorHeightMm)
    {
        if (doorWidthMm is not { } doorW || doorHeightMm is not { } doorH) return true;

        return (dim.WidthMm <= doorW && dim.HeightMm <= doorH)
               || (dim.HeightMm <= doorW && dim.WidthMm <= doorH);
    }

    /// <summary>
    /// Parça ya kasa tabanındadır ya da tabanının en az <paramref name="minRatio"/> kadarı
    /// altındaki yüzeylerce taşınır (varsayılan %90; plan seçeneğiyle %50'ye kadar gevşer).
    /// </summary>
    public static bool HasSupport(
        Position3D pos, Dimensions3D dim, IReadOnlyList<PlacedItem> placed,
        double minRatio = MinimumSupportRatio)
    {
        if (pos.Z == 0) return true;

        var footprint = (long)dim.LengthMm * dim.WidthMm;
        long supportedArea = 0;

        foreach (var p in placed)
        {
            if (p.Position.Z + p.OrientedDimensions.HeightMm != pos.Z) continue;

            var overlapX = Math.Max(0L, Math.Min((long)pos.X + dim.LengthMm, (long)p.Position.X + p.OrientedDimensions.LengthMm)
                                        - Math.Max(pos.X, p.Position.X));
            var overlapY = Math.Max(0L, Math.Min((long)pos.Y + dim.WidthMm, (long)p.Position.Y + p.OrientedDimensions.WidthMm)
                                        - Math.Max(pos.Y, p.Position.Y));
            supportedArea += overlapX * overlapY;
        }

        return supportedArea >= minRatio * footprint;
    }

    /// <summary>«Ağır yük hafifin üstüne konmaz» kuralında oran toleransı (%10).</summary>
    public const double HeavyOnLightTolerance = 1.1;

    /// <summary>Oran toleransına eklenen mutlak pay (kg) — çok hafif kolilerde kuralın titremesini önler.</summary>
    public const double HeavyOnLightSlackKg = 0.5;

    /// <summary>«Büyük taban küçüğün üstüne konmaz» kuralında taban alanı toleransı (%5).</summary>
    public const double BigOnSmallTolerance = 1.05;

    /// <summary>
    /// Parçanın <b>kendi</b> istif kuralının, üstüne denk gelen mevcut parçalarca ihlal edilip
    /// edilmediği — <see cref="RespectsStackingRules"/>'ın ayna görüntüsü. Bir parça mevcut bir
    /// yığının altına sokulduğunda (sarkan kutunun altını doldurma) üstündeki yük artık ona
    /// oturur; NotStackable/MustBeOnTop parça bunu hiç kabul etmez, FragileTopOnly üstteki
    /// yığının toplam ağırlığına sınırını uygular. <paramref name="weightKg"/> verilirse genel
    /// «ağır yük hafifin üstüne konmaz» kuralı da denetlenir.
    /// </summary>
    public static bool RespectsStackingRulesAsBase(
        Position3D pos, Dimensions3D dim, StackingRule rule, double? maxStackWeightOnTopKg,
        IReadOnlyList<PlacedItem> placed, double? weightKg = null, StackingPolicy? policy = null)
    {
        policy ??= StackingPolicy.Default;
        var top = pos.Z + dim.HeightMm;
        var limit = EffectiveTopLimit(rule, maxStackWeightOnTopKg, weightKg);
        double loadAbove = 0;

        foreach (var above in placed)
        {
            if (above.Position.Z < top) continue;
            if (!OverlapsInPlan(pos, dim, above)) continue;

            loadAbove += above.WeightKg;
            if (above.Position.Z != top) continue;   // aşağıdakiler yalnız doğrudan temas için

            if (rule is StackingRule.NotStackable or StackingRule.MustBeOnTop) return false;

            if (policy.NoHeavyOnLight && weightKg is { } own
                && above.WeightKg > own * HeavyOnLightTolerance + HeavyOnLightSlackKg)
                return false;
        }

        return limit is not { } max || loadAbove <= max;
    }

    /// <summary>
    /// İstifleme kurallarını uygular:
    /// <list type="bullet">
    /// <item><c>NotStackable</c> / <c>MustBeOnTop</c> bir parçanın üstüne hiçbir şey konamaz.</item>
    /// <item><c>FragileTopOnly</c> parçanın üstündeki <b>bütün yığın</b> sınırı aşamaz — yük
    /// zincir boyunca aşağı aktarılır, yalnız doğrudan alttaki parçaya bakılmaz.</item>
    /// <item><c>MustBeOnTop</c> parça, altında başka parça olsa bile en üstte kalmalıdır
    /// (kendisi bir şeyin üstüne konabilir).</item>
    /// <item>Genel kurallar (<see cref="StackingPolicy"/>): ağır yük hafifin, büyük taban
    /// küçüğün üstüne konmaz.</item>
    /// <item>Aynı kalemden en fazla <paramref name="maxStackCount"/> kat üst üste gelir
    /// (<paramref name="cargoItemId"/> ile birlikte verilirse).</item>
    /// </list>
    /// </summary>
    public static bool RespectsStackingRules(
        Position3D pos, Dimensions3D dim, double weightKg, IReadOnlyList<PlacedItem> placed,
        StackingPolicy? policy = null, Guid? cargoItemId = null, int? maxStackCount = null)
    {
        policy ??= StackingPolicy.Default;

        // Bu parçanın doğrudan üstüne oturacağı yüzeyler.
        if (pos.Z > 0)
        {
            long largestBase = 0;
            var sameItemLevel = 0;

            foreach (var beneath in placed)
            {
                if (beneath.Position.Z + beneath.OrientedDimensions.HeightMm != pos.Z) continue;
                if (!OverlapsInPlan(pos, dim, beneath)) continue;

                if (beneath.StackingRule is StackingRule.NotStackable or StackingRule.MustBeOnTop) return false;

                if (policy.NoHeavyOnLight
                    && weightKg > beneath.WeightKg * HeavyOnLightTolerance + HeavyOnLightSlackKg)
                    return false;

                largestBase = Math.Max(largestBase,
                    (long)beneath.OrientedDimensions.LengthMm * beneath.OrientedDimensions.WidthMm);

                if (cargoItemId is { } id && beneath.CargoItemId == id)
                    sameItemLevel = Math.Max(sameItemLevel, StackLevel(beneath, placed));
            }

            if (policy.NoBigOnSmall && largestBase > 0
                && (double)dim.LengthMm * dim.WidthMm > largestBase * BigOnSmallTolerance)
                return false;

            if (maxStackCount is { } maxCount && sameItemLevel + 1 > maxCount) return false;
        }

        foreach (var other in placed)
        {
            if (!OverlapsInPlan(pos, dim, other)) continue;

            var topOfOther = other.Position.Z + other.OrientedDimensions.HeightMm;
            if (pos.Z < topOfOther) continue;   // yalnız bu parçanın altında kalanlar

            // MustBeOnTop parçanın üstüne sonradan bir şey konmasın diye, bu parça mevcut bir
            // MustBeOnTop parçanın üzerine denk geliyorsa reddedilir (araya boşluk bırakılsa da).
            if (other.StackingRule == StackingRule.MustBeOnTop) return false;

            // Kırılgan parçanın sınırı üstündeki bütün yığına uygulanır: bu parça ona doğrudan
            // değmese de ağırlığı aradaki parçalar üzerinden aşağı aktarılır.
            if (EffectiveTopLimit(other.StackingRule, other.MaxStackWeightOnTopKg, other.WeightKg) is { } limit
                && LoadAbove(other, placed) + weightKg > limit)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Parçanın üstüne binebilecek azami ağırlık. Yalnız kırılgan parçada vardır; sınır
    /// girilmemişse parçanın kendi ağırlığı alınır — "hafif yük" seçip kg yazmamak, kuralın hiç
    /// uygulanmaması anlamına gelmemeli.
    /// </summary>
    public static double? EffectiveTopLimit(StackingRule rule, double? maxStackWeightOnTopKg, double? ownWeightKg) =>
        rule == StackingRule.FragileTopOnly ? maxStackWeightOnTopKg ?? ownWeightKg : null;

    /// <summary>Parçanın üstündeki (plan görünümünde örtüşen) bütün yükün ağırlığı — temkinli üst sınır.</summary>
    private static double LoadAbove(PlacedItem item, IReadOnlyList<PlacedItem> placed)
    {
        var top = item.Position.Z + item.OrientedDimensions.HeightMm;
        double load = 0;

        foreach (var p in placed)
            if (!ReferenceEquals(p, item) && p.Position.Z >= top && OverlapsInPlan(p.Position, p.OrientedDimensions, item))
                load += p.WeightKg;

        return load;
    }

    /// <summary>Parça, kendi kaleminden kaçıncı kat? (Tabanda ya da başka kalemin üstünde = 1.)</summary>
    private static int StackLevel(PlacedItem item, IReadOnlyList<PlacedItem> placed)
    {
        var level = 1;
        foreach (var beneath in placed)
        {
            if (beneath.CargoItemId != item.CargoItemId || ReferenceEquals(beneath, item)) continue;
            if (beneath.Position.Z + beneath.OrientedDimensions.HeightMm != item.Position.Z) continue;
            if (!OverlapsInPlan(item.Position, item.OrientedDimensions, beneath)) continue;

            level = Math.Max(level, StackLevel(beneath, placed) + 1);
        }

        return level;
    }

    /// <summary>
    /// LIFO (son giren ilk çıkar) teslim kuralı — <b>erişilebilirlik</b> olarak. Kasa arkadan
    /// boşaltılır; kapı X ekseninin sonundadır.
    ///
    /// <para>Bir parça, kendinden <b>sonra</b> teslim edilecek bir parça onun önünde (kapı
    /// tarafında, aynı en ve yükseklik bandında) ya da üstünde duruyorsa engellenmiş olur: o
    /// durakta indirmek için önce sonraki durağın yükünü kaldırmak gerekir. Kural iki yönde
    /// denetlenir — aday, sonraki durağın bir parçasının arkasına/altına giremez; önceki durağın
    /// bir parçasının önüne/üstüne de gelemez — çünkü motor parçaları hangi sırayla yerleştirirse
    /// yerleştirsin plan aynı ölçütle geçerli olmalıdır.</para>
    ///
    /// <para>Komşu şeritteki (en ekseninde örtüşmeyen) parça engel değildir; daha erken teslim
    /// edilecek yükün daha sonra teslim edilecek yükün üstüne konması da serbesttir.</para>
    ///
    /// <para>Teslim sırası bilinmeyen parçalar (null) kısıta dâhil değildir.</para>
    /// </summary>
    public static bool RespectsDeliveryOrder(
        Position3D pos, Dimensions3D dim, int? deliverySequence, IReadOnlyList<PlacedItem> placed)
    {
        if (deliverySequence is not { } sequence) return true;

        foreach (var other in placed)
        {
            if (other.DeliverySequence is not { } otherSequence || otherSequence == sequence) continue;

            var blocked = otherSequence > sequence
                // Sonraki durağın parçası adayın önünde ya da üstünde mi?
                ? InWayOf(other.Position, other.OrientedDimensions, pos, dim)
                // Aday, önceki durağın parçasının önünde ya da üstünde mi?
                : InWayOf(pos, dim, other.Position, other.OrientedDimensions);

            if (blocked) return false;
        }

        return true;
    }

    /// <summary>
    /// <paramref name="aPos"/> parçası, <paramref name="bPos"/> parçasının önünde (kapı tarafında,
    /// en ve yükseklikte örtüşerek) ya da üstünde (plan görünümünde örtüşerek) mi?
    /// </summary>
    // ── Devrilme riski ─────────────────────────────────────────────────────────

    /// <summary>Yüksekliği dar kenarının bu katını aşan parça "narin"dir: frenleme ve virajda devrilebilir.</summary>
    public const double SlendernessRatio = 2.0;

    /// <summary>Yan desteğin sayılması için komşunun parçanın yüksekliğinin en az bu kadarına değmesi gerekir.</summary>
    public const double MinimumBracingHeightRatio = 0.5;

    public static bool IsSlender(Dimensions3D dim) =>
        dim.HeightMm >= SlendernessRatio * Math.Min(dim.LengthMm, dim.WidthMm);

    /// <summary>
    /// Devrilme riski taşıyan parça sayısı: narin parça, dar yönünde iki yandan da ne kasa
    /// duvarına ne de yeterince yüksek bir komşuya yaslanıyorsa serbest durur. Bir yandan
    /// yaslanan parça spanzetle sabitlenebilir; iki yanı boş olanın sabitlenecek yeri yoktur.
    /// Boşluklu planda (<paramref name="gapMm"/>) aradaki boşluk takozla dolar, temas sayılır.
    /// </summary>
    public static int CountTipRisks(Dimensions3D bay, IReadOnlyList<PlacedItem> placed, int gapMm = 0) =>
        placed.Count(p => IsTipRisk(bay, p, placed, gapMm));

    private static bool IsTipRisk(Dimensions3D bay, PlacedItem p, IReadOnlyList<PlacedItem> placed, int gapMm)
    {
        var d = p.OrientedDimensions;
        if (!IsSlender(d)) return false;

        // Dar eksen boyunca iki yüz: X (boy) ya da Y (en).
        var alongX = d.LengthMm <= d.WidthMm;
        var low = alongX ? p.Position.X : p.Position.Y;
        var high = low + (alongX ? d.LengthMm : d.WidthMm);
        var wall = alongX ? bay.LengthMm : bay.WidthMm;

        bool Braced(bool lowSide)
        {
            if (lowSide ? low <= gapMm : high >= wall - gapMm) return true;

            foreach (var q in placed)
            {
                if (ReferenceEquals(q, p)) continue;
                var qd = q.OrientedDimensions;
                var qLow = alongX ? q.Position.X : q.Position.Y;
                var qHigh = qLow + (alongX ? qd.LengthMm : qd.WidthMm);

                var distance = lowSide ? low - qHigh : qLow - high;
                if (distance < 0 || distance > gapMm) continue;

                // Yan yüzler karşılıklı mı (öbür yatay eksende çakışma) ve yeterince yüksek mi?
                var sideways = alongX
                    ? Lap(p.Position.Y, d.WidthMm, q.Position.Y, qd.WidthMm)
                    : Lap(p.Position.X, d.LengthMm, q.Position.X, qd.LengthMm);
                if (!sideways) continue;

                var contact = Math.Min(p.Position.Z + d.HeightMm, q.Position.Z + qd.HeightMm)
                              - Math.Max(p.Position.Z, q.Position.Z);
                if (contact >= MinimumBracingHeightRatio * d.HeightMm) return true;
            }

            return false;
        }

        return !Braced(lowSide: true) && !Braced(lowSide: false);
    }

    // ── Yanal ortalama ─────────────────────────────────────────────────────────

    /// <summary>
    /// Kasa boyunca birbirinden bağımsız dilimleri (X'te çakışmayan parça grupları) genişlikte
    /// ortalar. Motor parçaları sol duvardan başlayarak dizer; tek sıra kalan dilim bütün yükünü
    /// bir yana verir ve araç o tarafa yatar. Dilim üstündekilerle birlikte kayar ve dilimler X'te
    /// ayrık olduğu için çakışma ya da desteksiz parça doğmaz. Teslim sırasını bozan kaydırma
    /// yapılmaz — o dilim olduğu yerde kalır.
    /// </summary>
    public static IReadOnlyList<PlacedItem> CenterSlicesLaterally(
        Dimensions3D bay, IReadOnlyList<PlacedItem> placed, int gapMm = 0)
    {
        if (placed.Count == 0) return placed;

        var result = placed.ToList();

        foreach (var slice in Slices(result, gapMm))
        {
            var minY = slice.Min(i => result[i].Position.Y);
            var maxY = slice.Max(i => result[i].Position.Y + result[i].OrientedDimensions.WidthMm);
            var shift = (bay.WidthMm - (maxY - minY)) / 2 - minY;
            if (shift == 0) continue;

            var moved = result.ToList();
            foreach (var i in slice)
                moved[i] = moved[i] with
                {
                    Position = moved[i].Position with { Y = moved[i].Position.Y + shift },
                };

            if (CountBlockedDeliveries(moved) > CountBlockedDeliveries(result)) continue;
            result = moved;
        }

        return result;
    }

    /// <summary>
    /// X aralıkları birbirine değmeyen parça grupları (indeksleriyle), burundan kapıya. Boşluklu
    /// planda aradaki mesafe boşluktan azsa iki parça aynı dilimdedir: ayrı kaysalar yanlardaki
    /// boşluk daralabilirdi.
    /// </summary>
    private static List<List<int>> Slices(List<PlacedItem> items, int gapMm)
    {
        var order = Enumerable.Range(0, items.Count).OrderBy(i => items[i].Position.X).ToList();
        var slices = new List<List<int>>();
        var current = new List<int>();
        long end = long.MinValue;

        foreach (var i in order)
        {
            var x = items[i].Position.X;
            if (current.Count > 0 && x >= end + gapMm)
            {
                slices.Add(current);
                current = [];
                end = long.MinValue;
            }

            current.Add(i);
            end = Math.Max(end, (long)x + items[i].OrientedDimensions.LengthMm);
        }

        if (current.Count > 0) slices.Add(current);
        return slices;
    }

    /// <summary>
    /// Önündeki ya da üstündeki sonraki durak yükü yüzünden ara durakta çıkarılamayan parça
    /// sayısı — esnek rota kipinde planın ne kadar ödün verdiğini gösterir.
    /// </summary>
    public static int CountBlockedDeliveries(IReadOnlyList<PlacedItem> placed) =>
        placed.Count(b => b.DeliverySequence is { } bSeq && placed.Any(a =>
            a.DeliverySequence is { } aSeq && aSeq > bSeq
            && InWayOf(a.Position, a.OrientedDimensions, b.Position, b.OrientedDimensions)));

    private static bool InWayOf(Position3D aPos, Dimensions3D aDim, Position3D bPos, Dimensions3D bDim)
    {
        if (!Lap(aPos.Y, aDim.WidthMm, bPos.Y, bDim.WidthMm)) return false;

        var inFront = aPos.X >= (long)bPos.X + bDim.LengthMm && Lap(aPos.Z, aDim.HeightMm, bPos.Z, bDim.HeightMm);
        var onTop = aPos.Z >= (long)bPos.Z + bDim.HeightMm && Lap(aPos.X, aDim.LengthMm, bPos.X, bDim.LengthMm);
        return inFront || onTop;
    }

    /// <summary>İki aralık pozitif uzunlukta örtüşüyor mu (kenar teması örtüşme değildir)?</summary>
    private static bool Lap(int a, int aLength, int b, int bLength) =>
        Math.Min((long)a + aLength, (long)b + bLength) - Math.Max(a, b) > 0;

    /// <summary>İki parça plan görünümünde (X-Y) çakışıyor mu?</summary>
    private static bool OverlapsInPlan(Position3D pos, Dimensions3D dim, PlacedItem other) =>
        pos.X < (long)other.Position.X + other.OrientedDimensions.LengthMm &&
        other.Position.X < (long)pos.X + dim.LengthMm &&
        pos.Y < (long)other.Position.Y + other.OrientedDimensions.WidthMm &&
        other.Position.Y < (long)pos.Y + dim.WidthMm;

    /// <summary>Euro palet tabanı (mm): yük metresi ve palet yeri bu ölçüye göre sayılır.</summary>
    public const int EuroPalletLengthMm = 1_200, EuroPalletWidthMm = 800;

    /// <summary>LDM'nin dayandığı standart kasa genişliği: 1 yük metresi = 2,4 m² taban.</summary>
    public const int LoadingMetreWidthMm = 2_400;

    /// <summary>
    /// Taban kullanımı — taşıyıcının fiyatlandırdığı ve yükleyicinin sorduğu sayılar.
    /// Yük boyu en uçtaki parçanın bittiği yerdir; LDM bu boyun kasa genişliğiyle orantılı
    /// karşılığıdır (tam genişlikli dorsede yük boyuna eşit, dar kasada daha az). Palet yeri,
    /// zemine oturan parçaların taban alanının euro palete bölümüdür: parça palette olmasa da
    /// kapladığı taban bir başka paletin konamayacağı yerdir.
    /// </summary>
    /// <summary>Karayolunda izin verilen azami araç yüksekliği (mm).</summary>
    public const int MaxRoadHeightMm = 4_000;

    /// <summary>Yerleşimin taban kullanımını hesaplar.</summary>
    /// <param name="deckHeightMm">Kasa tabanının yerden yüksekliği; verilirse yerden ölçüler de hesaplanır.</param>
    public static FloorMetrics? ComputeFloorMetrics(
        Dimensions3D bay, IReadOnlyList<PlacedItem> placed, int? deckHeightMm = null)
    {
        if (placed.Count == 0) return null;

        var loadLength = placed.Max(p => p.Position.X + p.OrientedDimensions.LengthMm);
        var frontGap = placed.Min(p => p.Position.X);

        // Yığılan parçalar alttakinin tabanına oturur; zemindekiler birbiriyle çakışmaz.
        var floorAreaMm2 = placed.Where(p => p.Position.Z == 0)
            .Sum(p => (double)p.OrientedDimensions.LengthMm * p.OrientedDimensions.WidthMm);
        const double palletArea = (double)EuroPalletLengthMm * EuroPalletWidthMm;

        // Küçük yuvarlama payı: 33,02 palet alanı 34 yer değil, 33 yer demektir.
        var palletsUsed = (int)Math.Ceiling(floorAreaMm2 / palletArea - 0.05);
        var palletsTotal = Math.Max(
            bay.LengthMm / EuroPalletLengthMm * (bay.WidthMm / EuroPalletWidthMm),
            bay.LengthMm / EuroPalletWidthMm * (bay.WidthMm / EuroPalletLengthMm));

        var widthFactor = Math.Min(1.0, (double)bay.WidthMm / LoadingMetreWidthMm);
        var ldm = Math.Round(loadLength / 1_000.0 * widthFactor, 2);

        // Ön yarı (burun tarafı) ağırlığı: ortadan geçen parçanın ağırlığı iki yarıdaki boyuyla
        // orantılı bölünür.
        var half = bay.LengthMm / 2.0;
        double frontKg = 0, totalKg = 0;
        foreach (var p in placed)
        {
            var length = p.OrientedDimensions.LengthMm;
            if (length <= 0) continue;
            var inFront = Math.Clamp(half - p.Position.X, 0, length);
            frontKg += p.WeightKg * inFront / length;
            totalKg += p.WeightKg;
        }
        var frontHalfPercent = totalKg > 0 ? Math.Round(100.0 * frontKg / totalKg, 1) : 0;

        // Yükseklik: yükün tepesi ve ağırlık merkezi, taban yüksekliği biliniyorsa yerden.
        var loadTop = placed.Max(p => p.Position.Z + p.OrientedDimensions.HeightMm);
        var cogZ = totalKg > 0
            ? placed.Sum(p => p.WeightKg * (p.Position.Z + p.OrientedDimensions.HeightMm / 2.0)) / totalKg
            : 0;

        return new FloorMetrics(
            loadLength, frontGap, Math.Max(0, bay.LengthMm - loadLength), ldm,
            Math.Max(0, palletsUsed), palletsTotal, frontHalfPercent,
            loadTop, deckHeightMm,
            deckHeightMm is { } deck ? deck + loadTop : null,
            deckHeightMm is { } deck2 ? (int)Math.Round(deck2 + cogZ) : null);
    }

    public static (double VolumePercent, double WeightPercent) ComputeUtilization(
        CargoBaySpec spec, IReadOnlyList<PlacedItem> placed, double totalWeightKg)
    {
        var placedVolume = placed.Sum(p => p.OrientedDimensions.VolumeMm3);
        var bayVolume = spec.Bay.VolumeMm3;

        var volumePct = bayVolume == 0 ? 0 : 100.0 * placedVolume / bayVolume;
        var weightPct = spec.MaxPayloadKg == 0 ? 0 : 100.0 * totalWeightKg / spec.MaxPayloadKg;

        return (Math.Round(volumePct, 1), Math.Round(weightPct, 1));
    }

    /// <summary>
    /// Yükün ağırlık merkezi — her parçanın merkezi, ağırlığıyla ağırlıklandırılarak toplanır.
    /// Yanal sapma (Y ekseni) araç devrilme dengesini, boyuna konum (X ekseni) aks yükü
    /// dağılımını etkiler; ikisi de kullanıcıya yüzde olarak sunulur.
    /// </summary>
    public static CentreOfGravity? ComputeCentreOfGravity(
        CargoBaySpec spec, IReadOnlyList<PlacedItem> placed, double totalWeightKg)
    {
        if (placed.Count == 0 || totalWeightKg <= 0) return null;

        double sumX = 0, sumY = 0, sumZ = 0;
        foreach (var p in placed)
        {
            sumX += p.WeightKg * (p.Position.X + p.OrientedDimensions.LengthMm / 2.0);
            sumY += p.WeightKg * (p.Position.Y + p.OrientedDimensions.WidthMm / 2.0);
            sumZ += p.WeightKg * (p.Position.Z + p.OrientedDimensions.HeightMm / 2.0);
        }

        var x = sumX / totalWeightKg;
        var y = sumY / totalWeightKg;
        var z = sumZ / totalWeightKg;

        // Yanal sapma: orta eksenden uzaklığın yarı genişliğe oranı (%0 ortada, %100 duvarda).
        var halfWidth = spec.Bay.WidthMm / 2.0;
        var lateral = halfWidth <= 0 ? 0 : Math.Abs(y - halfWidth) / halfWidth * 100;

        // Boyuna konum: kasa boyunca yüzde (%0 kabin tarafı, %100 kapı tarafı).
        var longitudinal = spec.Bay.LengthMm <= 0 ? 0 : x / spec.Bay.LengthMm * 100;

        return new CentreOfGravity(
            Math.Round(x, 1), Math.Round(y, 1), Math.Round(z, 1),
            Math.Round(lateral, 1), Math.Round(longitudinal, 1));
    }

    /// <summary>
    /// Aks yükü dağılımı — her parçanın ağırlığı, ağırlık merkezinin kasa boyunca konumuna göre
    /// ön ve arka aksa paylaştırılır. Aracın aks geometrisi girilmişse moment dengesi ve dingil
    /// bölgeleri (<see cref="AxleLoads"/>), girilmemişse yükü kasa uçlarına paylaştıran basit
    /// kaldıraç modeli kullanılır. Aks sınırı tanımlı değilse plan geçerli sayılır.
    /// </summary>
    public static (double FrontKg, double RearKg, bool Valid) ComputeAxleBalance(
        CargoBaySpec spec, IReadOnlyList<PlacedItem> placed)
    {
        double bayLength = spec.Bay.LengthMm;
        if (spec.Bay.LengthMm == 0) return (0, 0, true);

        if (spec.Axles is { } axles)
        {
            var (front, rear) = AxleLoads.Reactions(axles, placed);
            return (Math.Round(front, 1), Math.Round(rear, 1), AxleLoads.IsWithinLimits(spec, placed));
        }

        double frontKg = 0, rearKg = 0;
        foreach (var p in placed)
        {
            var centerX = p.Position.X + p.OrientedDimensions.LengthMm / 2.0;
            var frontShare = 1 - centerX / bayLength;

            frontKg += p.WeightKg * frontShare;
            rearKg += p.WeightKg * (1 - frontShare);
        }

        var valid =
            (spec.MaxFrontAxleLoadKg is not { } maxFront || frontKg <= maxFront) &&
            (spec.MaxRearAxleLoadKg is not { } maxRear || rearKg <= maxRear);

        return (Math.Round(frontKg, 1), Math.Round(rearKg, 1), valid);
    }
}

/// <summary>Taban kullanımı (bkz. <see cref="PlacementRules.ComputeFloorMetrics"/>); uzunluklar mm.</summary>
/// <param name="LoadLengthMm">Burun duvarından en uçtaki parçanın bittiği yere kadar.</param>
/// <param name="FrontGapMm">Burun duvarı ile ilk parça arasındaki boşluk.</param>
/// <param name="DoorGapMm">Yükün bittiği yerden kapıya kadar boş kalan kasa.</param>
/// <param name="LoadingMetres">Yük metresi (LDM).</param>
/// <param name="PalletPlacesUsed">Zemine oturan yükün kapladığı euro palet yeri.</param>
/// <param name="PalletPlacesTotal">Kasanın aldığı euro palet yeri.</param>
/// <param name="FrontHalfWeightPercent">Yükün burun tarafındaki yarıda kalan ağırlık payı; kalanı kapı yarısında.</param>
/// <param name="LoadTopMm">Yükün kasa tabanından en yüksek noktası.</param>
/// <param name="DeckHeightMm">Kasa tabanının yerden yüksekliği; bilinmiyorsa null.</param>
/// <param name="LoadTopAboveGroundMm">Yükün tepesinin yerden yüksekliği (açık kasada araç yüksekliği).</param>
/// <param name="CentreOfGravityAboveGroundMm">Yükün ağırlık merkezinin yerden yüksekliği — devrilme riskinin ölçüsü.</param>
public sealed record FloorMetrics(
    int LoadLengthMm, int FrontGapMm, int DoorGapMm, double LoadingMetres,
    int PalletPlacesUsed, int PalletPlacesTotal, double FrontHalfWeightPercent = 0,
    int LoadTopMm = 0, int? DeckHeightMm = null, int? LoadTopAboveGroundMm = null,
    int? CentreOfGravityAboveGroundMm = null)
{
    /// <summary>Yük, yerden yasal araç yüksekliğini aşıyor mu (açık kasa ve tenteli için anlamlı).</summary>
    public bool ExceedsRoadHeight => LoadTopAboveGroundMm > PlacementRules.MaxRoadHeightMm;
}
