using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Sefer — bir aracın bir yolculuğu. İki rolü birden taşır:
///
/// <list type="bullet">
///   <item><b>Operasyonel:</b> orkestrasyon çıktısı olarak bir sürücü/araç için sıralı duraklar
///         (<see cref="ManifestStop"/>).</item>
///   <item><b>Ticari:</b> hangi siparişlerin aynı araçta konsolide edildiği ve sefer maliyetinin
///         aralarında nasıl paylaşıldığı (<see cref="ManifestOrder"/>).</item>
/// </list>
///
/// <para>Parsiyel (LTL) taşımacılığın tamamı ikinci role dayanır: üç müşterinin yükünü aynı tıra
/// koyup maliyeti paylaştırmak. Ayrı bir "Load" kavramı eklenmedi — bu varlık zaten aracın
/// fiziksel seferini temsil ediyordu, ikinci bir eşanlamlı kavram kalabalık yaratırdı.</para>
/// </summary>
public sealed class Manifest : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;
    public string? InternalId { get; private set; }

    public Guid? DriverId { get; private set; }
    public Guid? VehicleId { get; private set; }

    /// <summary>
    /// Seferde çekilen dorse. Çekici–dorse operasyonunda taşımayı fiilen yapan kasa
    /// dorsedir: e-İrsaliyedeki dorse plakası, kapasite kontrolü ve soğuk zincir
    /// koşulları buradan gelir. Tek parça kamyonda boş kalır.
    /// </summary>
    public Guid? TrailerId { get; private set; }

    /// <summary>Sefere dorse bağlar ya da bağı kaldırır.</summary>
    public void SetTrailer(Guid? trailerId) => TrailerId = trailerId;
    public string Status { get; private set; } = "draft";   // draft | in_progress | completed | cancelled

    public DateTime? ScheduledDate { get; private set; }
    public DateTime? StartedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    public double? TotalDistanceMeters { get; private set; }
    public double? TotalDurationSeconds { get; private set; }
    public int StopCount { get; private set; }
    public string? Notes { get; private set; }

    // ── Konsolidasyon (Adım 3) ──────────────────────────────────────────────

    public TransportMode Mode { get; private set; } = TransportMode.Full;

    /// <summary>
    /// Seferin toplam taşıma maliyeti (kuruş) — akaryakıt, sürücü, geçiş, amortisman.
    /// Siparişlere bu tutar paylaştırılır.
    /// </summary>
    public long LinehaulCost { get; private set; }

    public CostAllocationBasis AllocationBasis { get; private set; } = CostAllocationBasis.ChargeableWeight;

    /// <summary>Sefere yüklenmiş toplam ağırlık (kg) — kapasite denetimi buna bakar.</summary>
    public double TotalWeightKg { get; private set; }

    public double TotalVolumeM3 { get; private set; }

    /// <summary>Toplam ücretlendirilebilir ağırlık — parsiyel fiyatlamanın ölçüsü.</summary>
    public double TotalChargeableWeightKg { get; private set; }

    public int OrderCount { get; private set; }

    private Manifest() { }

    public static Manifest Create(
        Guid? driverId, Guid? vehicleId, DateTime? scheduledDate = null, int stopCount = 0,
        double? totalDistanceMeters = null, double? totalDurationSeconds = null, string? notes = null,
        TransportMode mode = TransportMode.Full,
        CostAllocationBasis allocationBasis = CostAllocationBasis.ChargeableWeight) =>
        new()
        {
            PublicId = PublicIdGenerator.New("manifest"),
            DriverId = driverId,
            VehicleId = vehicleId,
            ScheduledDate = scheduledDate,
            StopCount = stopCount,
            TotalDistanceMeters = totalDistanceMeters,
            TotalDurationSeconds = totalDurationSeconds,
            Notes = notes?.Trim(),
            Status = "draft",
            Mode = mode,
            AllocationBasis = allocationBasis,
        };

    // Durum makinesi korumalı: draft → in_progress → completed | cancelled. Koruma olmadan
    // tamamlanmış bir sefer yeniden başlatılabiliyordu — bu da sürüş kaydı ve U-ETDS
    // bildirimini ikinci kez tetiklerdi.

    public void Start(DateTime at)
    {
        if (Status != "draft")
            throw new InvalidOperationException("Yalnız taslak durumundaki sefer başlatılabilir.");

        Status = "in_progress";
        StartedAt = at;
    }

    public void Complete(DateTime at)
    {
        if (Status != "in_progress")
            throw new InvalidOperationException("Yalnız yoldaki sefer tamamlanabilir.");

        Status = "completed";
        CompletedAt = at;
    }

    /// <summary>Sefer notuna satır ekler; mevcut not silinmez.</summary>
    public void AppendNote(string note)
    {
        if (string.IsNullOrWhiteSpace(note)) return;

        Notes = string.IsNullOrWhiteSpace(Notes) ? note.Trim() : $"{Notes}\n{note.Trim()}";
    }

    public void Cancel()
    {
        if (Status is not ("draft" or "in_progress"))
            throw new InvalidOperationException("Tamamlanmış ya da zaten iptal edilmiş sefer iptal edilemez.");

        Status = "cancelled";
    }

    /// <summary>
    /// Sürücü/araç değiştirir. Yalnız taslak seferde: yola çıkmış seferde sürücü değişimi
    /// sürüş kaydı ve U-ETDS bildirimini de taşımayı gerektirir — o senaryoda sefer iptal
    /// edilip yeniden oluşturulmalıdır.
    /// </summary>
    public void Reassign(Guid? driverId, Guid? vehicleId)
    {
        if (Status != "draft")
            throw new InvalidOperationException("Sürücü/araç yalnız taslak seferde değiştirilebilir.");

        DriverId = driverId;
        VehicleId = vehicleId;
    }

    public void SetTotals(double? distanceMeters, double? durationSeconds, int stopCount)
    {
        TotalDistanceMeters = distanceMeters;
        TotalDurationSeconds = durationSeconds;
        StopCount = stopCount;
    }

    /// <summary>
    /// Sefer maliyetini ve paylaştırma ölçüsünü belirler. Başlamış seferde de değiştirilebilir —
    /// gerçekleşen yakıt ve geçiş gideri ancak sefer bitince netleşir.
    /// </summary>
    public void SetCosting(long linehaulCost, CostAllocationBasis basis)
    {
        if (linehaulCost < 0) throw new ArgumentException("Sefer maliyeti negatif olamaz.", nameof(linehaulCost));

        LinehaulCost = linehaulCost;
        AllocationBasis = basis;
    }

    public void SetMode(TransportMode mode) => Mode = mode;

    /// <summary>Konsolidasyon toplamlarını günceller — sipariş eklenip çıkarıldıkça servis çağırır.</summary>
    public void SetLoadTotals(double weightKg, double volumeM3, double chargeableWeightKg, int orderCount)
    {
        TotalWeightKg = Math.Max(0, weightKg);
        TotalVolumeM3 = Math.Max(0, volumeM3);
        TotalChargeableWeightKg = Math.Max(0, chargeableWeightKg);
        OrderCount = Math.Max(0, orderCount);

        // Tek siparişli sefer komple, çok siparişli sefer parsiyeldir. Operatör bunu
        // SetMode ile ezebilir (ör. tek müşterinin iki siparişi hâlâ komple sayılabilir).
        if (Mode is TransportMode.Full or TransportMode.Partial)
            Mode = orderCount > 1 ? TransportMode.Partial : TransportMode.Full;
    }

    /// <summary>Sefer planlamaya açık mı — tamamlanmış ya da iptal edilmiş sefere yük eklenmez.</summary>
    public bool AcceptsOrders => Status is "draft" or "in_progress";
}
