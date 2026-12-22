using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Taşıma modu. Fiyatlandırma, planlama ve faturalama üçü de bu ayrıma göre değişir.
/// </summary>
public enum TransportMode
{
    /// <summary>Komple (FTL) — araç tek müşterinin yükünü taşır.</summary>
    Full = 0,

    /// <summary>Parsiyel (LTL) — birden çok müşterinin yükü aynı araçta, maliyet paylaşılır.</summary>
    Partial = 1,

    /// <summary>Toplama turu (milk run) — sabit güzergâhta çok noktadan toplama/dağıtım.</summary>
    MilkRun = 2,

    /// <summary>Karma taşıma — karayolu + demiryolu/denizyolu bacaklarını içerir.</summary>
    Intermodal = 3,

    /// <summary>Liman/terminal çekişi (drayage) — konteynerin kısa mesafe taşınması.</summary>
    Drayage = 4,
}

/// <summary>
/// Sefer maliyetinin siparişler arasında hangi ölçüye göre paylaştırılacağı.
/// </summary>
public enum CostAllocationBasis
{
    /// <summary>
    /// Ücretlendirilebilir ağırlığa göre — gerçek ağırlık ile desiden büyüğü.
    /// TR kargo/parsiyel taşımacılığının yerleşik ölçüsü, varsayılan budur.
    /// </summary>
    ChargeableWeight = 0,

    /// <summary>Gerçek ağırlığa göre — ağır ve yoğun yüklerde (çelik, mermer) daha adil.</summary>
    Weight = 1,

    /// <summary>Hacme göre — hafif ve hacimli yükte (mobilya, ambalaj).</summary>
    Volume = 2,

    /// <summary>Durak sayısına göre — maliyeti asıl yaratan duraklarsa.</summary>
    StopCount = 3,

    /// <summary>Eşit paylaşım — benzer büyüklükte yüklerde en basiti.</summary>
    Equal = 4,

    /// <summary>Elle — operatör her siparişin payını kendi girer.</summary>
    Manual = 5,
}

/// <summary>
/// Bir siparişin sefere katılımı ve sefer maliyetinden aldığı pay.
///
/// <para><b>Konsolidasyonun kalbi bu tablo:</b> üç müşterinin yükünü aynı tıra koyduğunda
/// 12.000 TL'lik sefer maliyetinin kime ne kadar yansıyacağını burası belirler. Pay
/// <see cref="Manifest.AllocationBasis"/>'e göre hesaplanır ve <see cref="CostShare"/>'da
/// <b>dondurulur</b> — sonradan sefere yeni sipariş eklenip paylar değişse bile faturalanmış
/// olanlar korunur.</para>
/// </summary>
public sealed class ManifestOrder : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid ManifestId { get; private set; }
    public Guid OrderId { get; private set; }

    /// <summary>Yükleme/boşaltma önceliği — LIFO planlamada ve durak sıralamasında kullanılır.</summary>
    public int Sequence { get; private set; }

    // ── Paylaştırma ölçüleri (sipariş sefere eklenirken dondurulur) ──────────
    // Koli sonradan düzenlense bile seferin maliyet dağılımı değişmemeli.

    public double WeightKg { get; private set; }
    public double VolumeM3 { get; private set; }

    /// <summary>Desi — hacmin kilogram karşılığı.</summary>
    public double Desi { get; private set; }

    /// <summary>Ücretlendirilebilir ağırlık: gerçek ağırlık ile desiden büyüğü.</summary>
    public double ChargeableWeightKg { get; private set; }

    public int StopCount { get; private set; }

    /// <summary>Bu siparişe düşen sefer maliyeti payı (kuruş).</summary>
    public long CostShare { get; private set; }

    /// <summary>Payın toplam içindeki oranı (%) — faturada gerekçe olarak gösterilir.</summary>
    public decimal SharePercent { get; private set; }

    /// <summary>Pay faturalandıysa ilgili belge; sonrasında yeniden paylaştırma bu satıra dokunmaz.</summary>
    public Guid? InvoiceId { get; private set; }

    public string? Notes { get; private set; }

    private ManifestOrder() { }

    public static ManifestOrder Create(
        Guid manifestId, Guid orderId, int sequence,
        double weightKg, double volumeM3, double desi, int stopCount, string? notes = null) =>
        new()
        {
            ManifestId = manifestId,
            OrderId = orderId,
            Sequence = sequence,
            WeightKg = Math.Max(0, weightKg),
            VolumeM3 = Math.Max(0, volumeM3),
            Desi = Math.Max(0, desi),
            ChargeableWeightKg = CargoUnits.ChargeableWeight(Math.Max(0, weightKg), Math.Max(0, desi)),
            StopCount = Math.Max(0, stopCount),
            Notes = notes?.Trim(),
        };

    /// <summary>Hesaplanan payı yazar. Faturalanmış satırda çağrılmaz (servis bunu süzer).</summary>
    public void SetShare(long costShare, decimal sharePercent)
    {
        if (InvoiceId is not null)
            throw new InvalidOperationException("Faturalanmış maliyet payı değiştirilemez.");

        CostShare = Math.Max(0, costShare);
        SharePercent = Math.Round(sharePercent, 2, MidpointRounding.AwayFromZero);
    }

    public void SetSequence(int sequence) => Sequence = Math.Max(0, sequence);

    public void AttachInvoice(Guid invoiceId) => InvoiceId = invoiceId;

    /// <summary>
    /// Paylaştırma ölçüsünün bu satırdaki değeri. Elle paylaştırmada anlamı yoktur
    /// (operatör tutarı doğrudan girer).
    /// </summary>
    public double BasisValue(CostAllocationBasis basis) => basis switch
    {
        CostAllocationBasis.ChargeableWeight => ChargeableWeightKg,
        CostAllocationBasis.Weight => WeightKg,
        CostAllocationBasis.Volume => VolumeM3,
        CostAllocationBasis.StopCount => StopCount,
        CostAllocationBasis.Equal => 1,
        _ => 0,
    };
}

/// <summary>
/// Sefer maliyetini siparişlere paylaştıran saf hesaplayıcı.
///
/// <para><b>Kuruş kaybı:</b> oranlı bölme küsurat bırakır (10.000 kuruş / 3 = 3333,33). Toplamın
/// tutması için son satıra kalan eklenir — aksi hâlde faturaların toplamı sefer maliyetini
/// tutmaz ve mutabakat bozulur.</para>
/// </summary>
public static class CostAllocator
{
    /// <summary>Tek bir siparişin payı.</summary>
    public sealed record Allocation(Guid ManifestOrderId, long Amount, decimal Percent);

    /// <summary>
    /// <paramref name="totalCost"/>'u satırlara paylaştırır. Ölçü toplamı sıfırsa (ör. hiçbir
    /// siparişin ağırlığı girilmemişse) eşit paylaşıma düşer — maliyeti tek satıra yıkmaktansa
    /// eşit bölmek daha az yanlıştır.
    /// </summary>
    public static IReadOnlyList<Allocation> Allocate(
        IReadOnlyList<ManifestOrder> orders, long totalCost, CostAllocationBasis basis)
    {
        if (orders.Count == 0 || totalCost <= 0) return [];

        // Elle paylaştırmada hesaplayıcı devreye girmez; mevcut paylar korunur.
        if (basis == CostAllocationBasis.Manual)
            return orders
                .Select(o => new Allocation(o.Id, o.CostShare,
                    totalCost == 0 ? 0 : Math.Round(o.CostShare * 100m / totalCost, 2)))
                .ToList();

        var weights = orders.Select(o => o.BasisValue(basis)).ToList();
        var sum = weights.Sum();

        // Ölçü yoksa eşit böl.
        if (sum <= 0)
        {
            weights = [.. Enumerable.Repeat(1d, orders.Count)];
            sum = orders.Count;
        }

        var result = new List<Allocation>(orders.Count);
        long allocated = 0;

        for (var i = 0; i < orders.Count; i++)
        {
            // Son satır kalanı alır — kuruş küsuratı kaybolmasın.
            var amount = i == orders.Count - 1
                ? totalCost - allocated
                : (long)Math.Round(totalCost * weights[i] / sum, MidpointRounding.AwayFromZero);

            allocated += amount;
            result.Add(new Allocation(orders[i].Id, amount,
                Math.Round(amount * 100m / totalCost, 2, MidpointRounding.AwayFromZero)));
        }

        return result;
    }
}
