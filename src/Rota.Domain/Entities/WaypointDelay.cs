using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Randevunun bağlayıcılık derecesi. Fabrika ve zincir market rampalarında randevu kaçırmak
/// aracın o gün boşa gitmesi demektir; hangi kuralın geçerli olduğu ceza tartışmasının temelidir.
/// </summary>
public enum AppointmentType
{
    /// <summary>Randevu yok — araç uygun olduğunda gider.</summary>
    None = 0,

    /// <summary>Zaman aralığı (ör. 09:00–12:00 arası) — aralık içinde varış zamanında sayılır.</summary>
    Window = 1,

    /// <summary>Kesin saat — sapma toleransı <see cref="Waypoint.FlexMinutes"/> ile sınırlı.</summary>
    Exact = 2,

    /// <summary>Sıra bekle (ilk gelen alınır) — randevu saati yok, bekleme normaldir.</summary>
    FirstComeFirstServed = 3,
}

/// <summary>
/// Gecikmenin kime yazılacağı. Ceza ve tazminat müzakeresinin dayanağı budur.
/// </summary>
public enum DelayFaultParty
{
    /// <summary>Henüz belirlenmedi — operatör inceleyecek.</summary>
    Undetermined = 0,

    /// <summary>Taşıyıcı kusuru — araç arızası, sürücü, yanlış planlama.</summary>
    Carrier = 1,

    /// <summary>Gönderici kusuru — yükleme gecikmesi, eksik evrak, hazır olmayan mal.</summary>
    Shipper = 2,

    /// <summary>Alıcı kusuru — boşaltmaya hazır olmama, rampa vermeme.</summary>
    Consignee = 3,

    /// <summary>Mücbir sebep — hava, doğal afet, yol kapanması, resmî işlem.</summary>
    ForceMajeure = 4,
}

/// <summary>Gecikmenin sebebi. Varsayılan sorumlu bu koddan türetilir.</summary>
public enum DelayReason
{
    Unknown = 0,

    /// <summary>Trafik yoğunluğu.</summary>
    Traffic = 1,

    /// <summary>Araç arızası.</summary>
    VehicleBreakdown = 2,

    /// <summary>Sürücü kaynaklı (dinlenme süresi, rahatsızlık, geç çıkış).</summary>
    DriverIssue = 3,

    /// <summary>Yükleme noktasında bekleme — mal hazır değildi.</summary>
    LoadingDelay = 4,

    /// <summary>Boşaltma noktasında bekleme — rampa verilmedi.</summary>
    UnloadingDelay = 5,

    /// <summary>Evrak eksikliği veya hatası.</summary>
    DocumentIssue = 6,

    /// <summary>Hava koşulları.</summary>
    Weather = 7,

    /// <summary>Gümrük/resmî işlem.</summary>
    Customs = 8,

    /// <summary>Yol kapalı, kaza, güzergâh değişikliği.</summary>
    RouteBlocked = 9,

    /// <summary>Diğer — açıklama zorunlu.</summary>
    Other = 99,
}

/// <summary>
/// Bir durakta yaşanan gecikmenin kaydı: ne kadar, neden ve <b>kimin kusuru</b>.
///
/// <para>Gecikme sistemde zaten takip durumuna düşüyordu ama kimin yüzünden olduğu kayda
/// geçmiyordu. Bu tablo ceza/tazminat müzakeresinin kanıtıdır: müşteri "aracınız 4 saat geç
/// geldi" dediğinde, gecikmenin 3 saatinin kendi rampasını vermemesinden kaynaklandığı
/// buradan gösterilir.</para>
///
/// <para><see cref="MinutesLate"/> sistem tarafından hesaplanır; <see cref="FaultParty"/> ise
/// sebepten türetilen bir <b>öneriyle</b> başlar ve operatör tarafından değiştirilebilir —
/// sorumluluk otomatik atanacak kadar basit bir karar değildir.</para>
/// </summary>
public sealed class WaypointDelay : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid WaypointId { get; private set; }

    /// <summary>Gecikmenin ait olduğu sipariş — raporlama ve müşteri iletişimi için.</summary>
    public Guid? OrderId { get; private set; }

    /// <summary>Planlanan varış (randevu penceresinin sonu ya da kesin saat).</summary>
    public DateTime PlannedAt { get; private set; }

    /// <summary>Fiili varış.</summary>
    public DateTime ActualAt { get; private set; }

    /// <summary>Tolerans düşüldükten sonraki net gecikme (dakika).</summary>
    public int MinutesLate { get; private set; }

    public DelayReason Reason { get; private set; }
    public DelayFaultParty FaultParty { get; private set; }

    /// <summary>Sorumluluk operatör tarafından mı belirlendi, yoksa sistem önerisi mi?</summary>
    public bool IsFaultConfirmed { get; private set; }

    public string? Description { get; private set; }

    /// <summary>Karşı taraf itiraz ettiyse işaretlenir — mutabakat toplantısında ayrı ele alınır.</summary>
    public bool IsDisputed { get; private set; }

    public DateTime DeterminedAt { get; private set; }

    private WaypointDelay() { }

    public static WaypointDelay Create(
        Guid waypointId, DateTime plannedAt, DateTime actualAt, int minutesLate,
        DateTime determinedAt, Guid? orderId = null,
        DelayReason reason = DelayReason.Unknown, string? description = null)
    {
        if (minutesLate < 0) throw new ArgumentException("Gecikme negatif olamaz.", nameof(minutesLate));

        return new WaypointDelay
        {
            PublicId = PublicIdGenerator.New("delay"),
            WaypointId = waypointId,
            OrderId = orderId,
            PlannedAt = plannedAt,
            ActualAt = actualAt,
            MinutesLate = minutesLate,
            Reason = reason,
            FaultParty = DefaultFaultFor(reason),
            DeterminedAt = determinedAt,
            Description = description?.Trim(),
        };
    }

    /// <summary>
    /// Sebep kodundan varsayılan sorumlu. Bu bir <b>öneri</b>dir: trafik gecikmesinin taşıyıcıya
    /// yazılması sektörde tartışmalıdır (planlamanın trafiği hesaba katması beklenir), ama
    /// nihai kararı operatör verir.
    /// </summary>
    public static DelayFaultParty DefaultFaultFor(DelayReason reason) => reason switch
    {
        DelayReason.Traffic or DelayReason.VehicleBreakdown or DelayReason.DriverIssue
            => DelayFaultParty.Carrier,

        DelayReason.LoadingDelay or DelayReason.DocumentIssue => DelayFaultParty.Shipper,
        DelayReason.UnloadingDelay => DelayFaultParty.Consignee,

        DelayReason.Weather or DelayReason.Customs or DelayReason.RouteBlocked
            => DelayFaultParty.ForceMajeure,

        _ => DelayFaultParty.Undetermined,
    };

    /// <summary>
    /// Operatörün sorumluluk kararı. Sebep de değiştirilebilir; sorumlu verilmezse yeni
    /// sebebin varsayılanı uygulanır.
    /// </summary>
    public void AssignFault(
        DelayFaultParty? faultParty, DelayReason? reason = null, string? description = null)
    {
        if (reason is { } newReason)
        {
            Reason = newReason;
            if (faultParty is null) FaultParty = DefaultFaultFor(newReason);
        }

        if (faultParty is { } party) FaultParty = party;
        if (description is not null) Description = description.Trim();

        IsFaultConfirmed = true;
    }

    public void SetDisputed(bool disputed) => IsDisputed = disputed;

    /// <summary>Süre yeniden hesaplandığında (varış damgası düzeltildi) güncellenir.</summary>
    public void UpdateTiming(DateTime plannedAt, DateTime actualAt, int minutesLate)
    {
        if (minutesLate < 0) throw new ArgumentException("Gecikme negatif olamaz.", nameof(minutesLate));

        PlannedAt = plannedAt;
        ActualAt = actualAt;
        MinutesLate = minutesLate;
    }
}
