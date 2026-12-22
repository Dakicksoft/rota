using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Sevkiyatta çıkan istisna türü. <see cref="Issue"/>'dan ayrıdır: Issue araç/sürücü
/// arızasını izler, bu ise <b>yükün başına gelen</b> ve teslimatın sonucunu değiştiren
/// olayı kayda geçirir — tazminat ve taşıyıcı performansı buradan beslenir.
/// </summary>
public enum ShipmentExceptionType
{
    /// <summary>Hasarlı teslim.</summary>
    Damaged = 0,

    /// <summary>Eksik teslim — sayım tutmadı.</summary>
    Shortage = 1,

    /// <summary>Fazla çıktı — irsaliyeden çok mal.</summary>
    Overage = 2,

    /// <summary>Alıcı teslim almadı.</summary>
    Refused = 3,

    /// <summary>Adres bulunamadı.</summary>
    AddressNotFound = 4,

    /// <summary>Alıcı yerinde yok.</summary>
    RecipientAbsent = 5,

    /// <summary>Kayıp.</summary>
    Lost = 6,

    /// <summary>Hırsızlık.</summary>
    Theft = 7,

    /// <summary>Soğuk zincir ihlali — sıcaklık aralığı dışına çıkıldı.</summary>
    TemperatureBreach = 8,

    /// <summary>Evrak eksik ya da hatalı.</summary>
    DocumentMissing = 9,

    /// <summary>Yanlış adrese teslim.</summary>
    MisDelivery = 10,

    Other = 99,
}

/// <summary>İstisnanın yaşam döngüsü.</summary>
public enum ShipmentExceptionStatus
{
    /// <summary>Sahadan bildirildi, incelenmedi.</summary>
    Open = 0,

    /// <summary>İnceleniyor — sorumluluk ve tazminat müzakeresi sürüyor.</summary>
    UnderReview = 1,

    /// <summary>Kapandı; tazminat ödendiyse tutarı kayıtlı.</summary>
    Resolved = 2,

    /// <summary>Talep reddedildi — kusur karşı tarafta ya da iddia doğrulanmadı.</summary>
    Rejected = 3,
}

/// <summary>
/// Sevkiyat istisnası — hasar, eksik teslim, ret, adres bulunamadı… hepsi tek disiplinde.
///
/// <para><b>Neden ayrı bir kayıt:</b> bu olaylar hem müşteriye açıklama hem taşıyıcıya
/// rücu doğurur. Serbest metin nota yazıldığında "bu ay kaç hasar yaşadık, kaçının parasını
/// aldık" sorusu yanıtlanamaz.</para>
/// </summary>
public sealed class ShipmentException : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid OrderId { get; private set; }

    /// <summary>Hangi durakta çıktı — teslimatın neresinde olduğu tazminatta belirleyici.</summary>
    public Guid? WaypointId { get; private set; }

    /// <summary>Etkilenen koli; tüm sevkiyatı ilgilendiriyorsa null.</summary>
    public Guid? ParcelId { get; private set; }

    public ShipmentExceptionType Type { get; private set; }
    public ShipmentExceptionStatus Status { get; private set; } = ShipmentExceptionStatus.Open;
    public DelayFaultParty FaultParty { get; private set; } = DelayFaultParty.Undetermined;

    /// <summary>Sorumluluk elle onaylandı mı — varsayılan öneri değil, karar.</summary>
    public bool IsFaultConfirmed { get; private set; }

    public string Description { get; private set; } = null!;

    /// <summary>Etkilenen adet (eksik/fazla teslimde sayım farkı).</summary>
    public int? AffectedQuantity { get; private set; }

    /// <summary>Talep edilen tazminat (kuruş).</summary>
    public long? ClaimAmount { get; private set; }

    /// <summary>Ödenen/mahsup edilen tutar (kuruş).</summary>
    public long? SettledAmount { get; private set; }

    /// <summary>Fotoğraf ya da tutanak dosyası — iddianın kanıtı.</summary>
    public Guid? EvidenceFileId { get; private set; }

    /// <summary>
    /// EDI sebep kodu. Kurumsal müşteriyle elektronik veri alışverişinde istisna bu kodla
    /// bildirilir; bizim enum'umuz onların kod setine birebir oturmaz.
    /// </summary>
    public string? EdiReasonCode { get; private set; }

    public Guid? ReportedByUserId { get; private set; }
    public DateTime OccurredAt { get; private set; }

    public string? ResolutionNote { get; private set; }
    public DateTime? ResolvedAt { get; private set; }

    private ShipmentException() { }

    public static ShipmentException Create(
        Guid orderId, ShipmentExceptionType type, string description, DateTime occurredAt,
        Guid? waypointId = null, Guid? parcelId = null, int? affectedQuantity = null,
        long? claimAmount = null, Guid? evidenceFileId = null, Guid? reportedByUserId = null,
        string? ediReasonCode = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        if (affectedQuantity is { } quantity) ArgumentOutOfRangeException.ThrowIfNegative(quantity);
        if (claimAmount is { } claim) ArgumentOutOfRangeException.ThrowIfNegative(claim);

        return new ShipmentException
        {
            PublicId = PublicIdGenerator.New("exc"),
            OrderId = orderId,
            WaypointId = waypointId,
            ParcelId = parcelId,
            Type = type,
            Description = description.Trim(),
            AffectedQuantity = affectedQuantity,
            ClaimAmount = claimAmount,
            EvidenceFileId = evidenceFileId,
            ReportedByUserId = reportedByUserId,
            EdiReasonCode = ediReasonCode?.Trim().ToUpperInvariant(),
            OccurredAt = occurredAt,
            // Sorumluluk önerisi tipinden türetilir; operatör onaylayana kadar öneri kalır.
            FaultParty = DefaultFault(type),
        };
    }

    /// <summary>
    /// Sorumluluğu belirler. Bu karar tazminat ve rücu doğurduğu için ayrı bir eylem;
    /// kaydı açan kişinin tahmini değil.
    /// </summary>
    public void AssignFault(DelayFaultParty party)
    {
        FaultParty = party;
        IsFaultConfirmed = true;

        if (Status == ShipmentExceptionStatus.Open)
            Status = ShipmentExceptionStatus.UnderReview;
    }

    public void StartReview()
    {
        if (Status == ShipmentExceptionStatus.Open)
            Status = ShipmentExceptionStatus.UnderReview;
    }

    /// <summary>Talebi kapatır. Ödeme yapılmadıysa <paramref name="settledAmount"/> sıfır olur.</summary>
    public void Resolve(DateTime at, long settledAmount = 0, string? note = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(settledAmount);

        Status = ShipmentExceptionStatus.Resolved;
        SettledAmount = settledAmount;
        ResolutionNote = note?.Trim();
        ResolvedAt = at;
    }

    public void Reject(DateTime at, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        Status = ShipmentExceptionStatus.Rejected;
        SettledAmount = 0;
        ResolutionNote = reason.Trim();
        ResolvedAt = at;
    }

    public void UpdateClaim(long? claimAmount, Guid? evidenceFileId, string? ediReasonCode)
    {
        if (claimAmount is { } claim) ArgumentOutOfRangeException.ThrowIfNegative(claim);

        ClaimAmount = claimAmount;
        EvidenceFileId = evidenceFileId;
        EdiReasonCode = ediReasonCode?.Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Kanıtı ekler. <see cref="UpdateClaim"/> tazminat tutarını da yeniden yazdığı için
    /// yalnızca dosya eklemek isteyen çağıran onu kullanamaz: fotoğraf yüklemek tazminat
    /// tutarını sıfırlardı.
    /// </summary>
    public void AttachEvidence(Guid fileId) => EvidenceFileId = fileId;

    public bool IsOpen => Status is ShipmentExceptionStatus.Open or ShipmentExceptionStatus.UnderReview;

    /// <summary>Talep edilip alınamayan tutar — zarar olarak kalan kısım.</summary>
    public long UnrecoveredAmount =>
        Status == ShipmentExceptionStatus.Resolved
            ? Math.Max(0, (ClaimAmount ?? 0) - (SettledAmount ?? 0))
            : 0;

    /// <summary>
    /// Tipe göre varsayılan sorumlu önerisi. Operatör değiştirebilir — "adres bulunamadı"
    /// çoğu zaman göndericinin verdiği adres yüzündendir ama sürücünün aramaması da olur.
    /// </summary>
    public static DelayFaultParty DefaultFault(ShipmentExceptionType type) => type switch
    {
        ShipmentExceptionType.Damaged or ShipmentExceptionType.Lost
            or ShipmentExceptionType.Theft or ShipmentExceptionType.MisDelivery
            or ShipmentExceptionType.TemperatureBreach => DelayFaultParty.Carrier,

        ShipmentExceptionType.AddressNotFound or ShipmentExceptionType.DocumentMissing
            or ShipmentExceptionType.Overage => DelayFaultParty.Shipper,

        ShipmentExceptionType.Refused or ShipmentExceptionType.RecipientAbsent => DelayFaultParty.Consignee,

        // Eksik teslimde kusur yükleme mi taşıma mı belli değildir; sayım gerekir.
        _ => DelayFaultParty.Undetermined,
    };

    public static string Label(ShipmentExceptionType type) => type switch
    {
        ShipmentExceptionType.Damaged => "Hasarlı teslim",
        ShipmentExceptionType.Shortage => "Eksik teslim",
        ShipmentExceptionType.Overage => "Fazla çıktı",
        ShipmentExceptionType.Refused => "Alıcı teslim almadı",
        ShipmentExceptionType.AddressNotFound => "Adres bulunamadı",
        ShipmentExceptionType.RecipientAbsent => "Alıcı yerinde yok",
        ShipmentExceptionType.Lost => "Kayıp",
        ShipmentExceptionType.Theft => "Hırsızlık",
        ShipmentExceptionType.TemperatureBreach => "Soğuk zincir ihlali",
        ShipmentExceptionType.DocumentMissing => "Evrak eksik",
        ShipmentExceptionType.MisDelivery => "Yanlış adrese teslim",
        _ => "Diğer",
    };
}
