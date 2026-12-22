using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;

namespace Rota.Infrastructure.Packing;

/// <summary>Tavlama benzetimi ayarları (<c>Packing</c> yapılandırma bölümü).</summary>
public sealed class PackingSettings
{
    public const string Key = "Packing";

    /// <summary>Kullanılacak motor: <c>annealing</c> (varsayılan, daha sıkı) | <c>extreme-point</c> (hızlı).</summary>
    public string Engine { get; set; } = "annealing";

    /// <summary>Deneme sayısı üst sınırı. Her deneme bir tam yerleştirme çalıştırır.</summary>
    public int MaxIterations { get; set; } = 150;

    /// <summary>
    /// Toplam süre için <b>güvenlik</b> sınırı (ms). Arama bütçesi <see cref="MaxIterations"/> ile
    /// belirlenir; bu sınır yalnız beklenmedik büyüklükte yüklerde devreye girer. Devreye girerse
    /// sonuç makinenin hızına bağlı kalacağı için uyarı günlüğe yazılır.
    /// </summary>
    public int TimeLimitMs { get; set; } = 10_000;

    /// <summary>
    /// Rastgelelik tohumu. Sabit tohum, aynı girdi için <b>aynı planı</b> üretir — plan
    /// yeniden hesaplandığında yerleşimin değişmemesi operasyon açısından önemlidir.
    /// </summary>
    public int Seed { get; set; } = 42;

    /// <summary>
    /// Bağımsız arama sayısı. Tek bir arama yolu başlangıca duyarlıdır (aynı bütçeyle tohuma göre
    /// 102–108 parça); her biri <see cref="MaxIterations"/> bütçeli, farklı sabit tohumlu birkaç
    /// arama paralel koşar ve en iyisi seçilir. Aramalar sırayla zemin, şerit ve duvar taramasının
    /// en iyi varyasyonundan başlar; 6 arama her başlangıcı iki farklı tohumla dener.
    /// </summary>
    public int Restarts { get; set; } = 6;
}

/// <summary>
/// Extreme-point sezgiselinin üstüne <b>tavlama benzetimi</b> (simulated annealing) katmanı.
///
/// <para>Extreme-point motoru birkaç sabit sıralama dener; bu katman <b>birim yerleştirme
/// sırasını</b> arama uzayı olarak alır. Motorun en iyi varyasyonundan başlar, sırayı küçük
/// hamlelerle bozar (aynı teslim grubu içinde iki birimi yer değiştirir ya da birini taşır; ara
/// sıra tarama yönünü değiştirir), sonucu ölçer, iyiyse tutar; kötü sonuçları da başlangıçta
/// belirli bir olasılıkla kabul ederek yerel optimumdan çıkar.</para>
///
/// <para>Sıra, motora <see cref="ExtremePointBinPackingEngine.PackOrdered"/> ile <b>olduğu gibi</b>
/// verilir. (Önceki sürüm kalem listesini karıştırıyordu; motor birimleri yeniden sıraladığı için
/// karıştırma siliniyor ve katman hiçbir planı değiştiremiyordu.)</para>
///
/// <para><b>Kısıtlar aynen korunur</b> — bu katman iç motoru çağırır, yerleştirme kurallarını
/// yeniden uygulamaz. Bütçe iterasyon sayısıdır ve tohum sabittir: aynı girdi hep aynı planı
/// verir.</para>
/// </summary>
public sealed class SimulatedAnnealingBinPackingEngine(
    PackingSettings settings,
    ILogger<SimulatedAnnealingBinPackingEngine> logger) : IBinPackingEngine
{
    /// <summary>Derin aramadaki ek aramaların deneme ve süre bütçesi, olağanın kaç katı.</summary>
    private const int DeepBudgetFactor = 3;

    private readonly ExtremePointBinPackingEngine _inner = new();

    public async Task<BinPackingResult> PackAsync(
        BinPackingRequest request, CancellationToken cancellationToken = default)
    {
        var options = ExtremePointBinPackingEngine.OptionsOf(request);
        var starts = _inner.PackBestPerScan(request, cancellationToken);
        var start = starts[0];

        // Tek birimlik yükte karıştırılacak bir şey yoktur; hızlı istekte derin arama istenmez.
        if (start.Units.Count < 2 || request.Quick || options.SearchDepth == SearchDepth.Fast) return start.Result;

        // Her arama farklı bir taramanın en iyi varyasyonundan başlar (çeşitlilik); başlangıçlar
        // ve tohumlar sabit, seçim (eşitlikte ilk arama) sabit — paralel koşmak sonucu
        // değiştirmez, yalnız bekleme süresini kısaltır.
        // Derin arama, olağan aramaları aynı tohumlarla aynen koşar ve üstüne bir o kadar daha uzun
        // arama ekler: en iyisi seçildiği için olağan sonuçtan kötü olamaz.
        var baseRestarts = Math.Max(1, settings.Restarts);
        var restarts = options.SearchDepth == SearchDepth.Deep ? baseRestarts * 2 : baseRestarts;
        var searches = await Task.WhenAll(Enumerable.Range(0, restarts).Select(r => Task.Run(
            () => Anneal(request, options, starts[r % starts.Count], unchecked(settings.Seed + r * 7_919),
                r < baseRestarts ? 1 : DeepBudgetFactor, cancellationToken),
            cancellationToken)));

        var best = searches.Aggregate((a, b) => b.Score > a.Score ? b : a);

        if (best.Score > start.Score)
            logger.LogDebug(
                "Tavlama iyileştirmesi: sığmayan {BaselineUnplaced}→{BestUnplaced}, hacim %{BaselineVolume:0.0}→%{BestVolume:0.0}",
                start.Result.UnplacedItems.Count, best.Result.UnplacedItems.Count,
                start.Result.VolumeUtilizationPercent, best.Result.VolumeUtilizationPercent);

        return best.Result;
    }

    /// <summary>Başlangıç varyasyonundan tek bir tavlama araması.</summary>
    private (BinPackingResult Result, double Score) Anneal(
        BinPackingRequest request, PackingOptions options, ExtremePointBinPackingEngine.Variant start,
        int seed, int budgetFactor, CancellationToken cancellationToken)
    {
        var maxIterations = settings.MaxIterations * budgetFactor;
        var timeLimitMs = settings.TimeLimitMs * budgetFactor;
        var enforceRoute = start.EnforceRoute;
        var best = start.Result;
        var bestScore = start.Score;
        var order = start.Units.ToList();
        var scan = start.Scan;
        var current = bestScore;

        var random = new Random(seed);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var scans = ExtremePointBinPackingEngine.ScanModes;

        for (var iteration = 0; iteration < maxIterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (stopwatch.ElapsedMilliseconds >= timeLimitMs)
            {
                logger.LogWarning(
                    "Tavlama süre sınırına ({Limit} ms) {Iteration}. iterasyonda ulaştı; sonuç bu kez makine hızına bağlı.",
                    timeLimitMs, iteration);
                break;
            }

            var candidateOrder = Perturb(order, random, options.Mode, enforceRoute);
            // Ara sıra öbür taramalardan birine geç.
            var candidateScan = random.NextDouble() < 0.1
                ? scans[(Array.IndexOf(scans, scan) + 1 + random.Next(scans.Length - 1)) % scans.Length]
                : scan;

            var candidate = _inner.PackOrdered(
                request.Vehicle, candidateOrder, candidateScan, request.Stacking, options, enforceRoute,
                cancellationToken, request.Fixed);
            var candidateScore = ExtremePointBinPackingEngine.Score(candidate, request.Vehicle, options, enforceRoute);

            // Sıcaklık iterasyonla doğrusal soğur: başta kötü çözümler de kabul edilir
            // (yerel optimumdan kaçış), sona doğru yalnızca iyileştirmeler.
            var temperature = 1.0 - (double)iteration / maxIterations;
            var delta = candidateScore - current;

            if (delta > 0 || (temperature > 0 && random.NextDouble() < Math.Exp(delta / (temperature * 0.05))))
            {
                order = candidateOrder;
                scan = candidateScan;
                current = candidateScore;
            }

            if (candidateScore > bestScore)
            {
                best = candidate;
                bestScore = candidateScore;
            }
        }

        return (best, bestScore);
    }

    /// <summary>
    /// Sırayı küçük bir hamleyle bozar: iki birimi yer değiştirir ya da bir birimi başka bir
    /// konuma taşır. Hamle <b>aynı teslim grubu içinde</b> kalır — gruplar arası sıra (geç teslim
    /// önce yüklenir) LIFO düzeninin temelidir ve bozulması neredeyse her zaman sığmayan yük üretir.
    /// </summary>
    private static List<CargoItemInput> Perturb(
        List<CargoItemInput> order, Random random, LoadingMode mode, bool enforceRoute)
    {
        var candidate = order.ToList();

        (int?, Guid?) Key(CargoItemInput unit) => ExtremePointBinPackingEngine.GroupKey(unit, mode, enforceRoute);

        var i = random.Next(candidate.Count);
        var group = Key(candidate[i]);

        // Gruplar sıralı olduğu için ardışıktır: i'nin grubunun sınırlarını bul.
        var lo = i;
        while (lo > 0 && Key(candidate[lo - 1]) == group) lo--;
        var hi = i;
        while (hi < candidate.Count - 1 && Key(candidate[hi + 1]) == group) hi++;
        if (hi == lo) return candidate;

        var j = random.Next(lo, hi + 1);
        if (i == j) j = j == hi ? lo : j + 1;

        if (random.NextDouble() < 0.5)
        {
            (candidate[i], candidate[j]) = (candidate[j], candidate[i]);
        }
        else
        {
            var item = candidate[i];
            candidate.RemoveAt(i);
            candidate.Insert(j, item);
        }

        return candidate;
    }
}
