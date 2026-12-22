using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Belgenin kime ait olduğu.</summary>
public enum DocumentHolderType
{
    Vehicle = 0,
    Driver = 1,
}

/// <summary>
/// Takip edilen belge türü. Türkiye'de karayolu taşımacılığında araç ve sürücünün
/// yola çıkabilmesi bu belgelerin geçerliliğine bağlıdır.
/// </summary>
public enum ComplianceDocumentType
{
    // ── Araç ────────────────────────────────────────────────────────────────────

    /// <summary>Araç muayenesi (TÜVTÜRK).</summary>
    Inspection = 0,

    /// <summary>Zorunlu trafik sigortası.</summary>
    TrafficInsurance = 1,

    /// <summary>Kasko — zorunlu değil.</summary>
    CascoInsurance = 2,

    /// <summary>Egzoz emisyon ölçümü.</summary>
    ExhaustEmission = 3,

    /// <summary>Ruhsat (tescil belgesi) — süresizdir.</summary>
    Registration = 4,

    /// <summary>Yetki belgesi (K1, L2, C2…) — taşımacılık izni.</summary>
    AuthorityCertificate = 5,

    /// <summary>Takograf kalibrasyonu.</summary>
    TachographCalibration = 6,

    /// <summary>ADR araç uygunluk belgesi — yalnızca tehlikeli madde taşımasında gerekir.</summary>
    AdrVehicleApproval = 7,

    /// <summary>Yeşil kart — yurt dışı sigortası.</summary>
    GreenCard = 8,

    // ── Sürücü ──────────────────────────────────────────────────────────────────

    /// <summary>Sürücü belgesi (ehliyet).</summary>
    DrivingLicence = 20,

    /// <summary>SRC mesleki yeterlilik belgesi.</summary>
    Src = 21,

    /// <summary>Psikoteknik değerlendirme belgesi.</summary>
    Psychotechnical = 22,

    /// <summary>Sürücü sağlık raporu.</summary>
    HealthReport = 23,

    /// <summary>ADR şoför eğitim sertifikası — tehlikeli madde taşımasında gerekir.</summary>
    AdrDriverTraining = 24,

    /// <summary>Pasaport — yurt dışı seferi.</summary>
    Passport = 25,

    /// <summary>Vize — yurt dışı seferi.</summary>
    Visa = 26,
}

/// <summary>
/// Araç ya da sürücüye ait resmî belge.
///
/// <para><b>Neden gerekli:</b> muayenesi geçmiş araç ya da psikoteknik süresi dolmuş
/// sürücü yola çıkarsa ceza kesilir, kaza hâlinde sigorta ödemeyebilir ve sorumluluk
/// şirkete kalır. Belgeler Excel'de takip edildiğinde süre dolduğu fark edilmez; sefer
/// atanırken kontrol edilmesi gerekir.</para>
/// </summary>
public sealed class ComplianceDocument : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public DocumentHolderType HolderType { get; private set; }

    /// <summary>Belgenin sahibi — <see cref="Vehicle"/> ya da <see cref="Driver"/> kimliği.</summary>
    public Guid HolderId { get; private set; }

    public ComplianceDocumentType Type { get; private set; }

    public string? DocumentNumber { get; private set; }
    public string? IssuingAuthority { get; private set; }

    public DateOnly IssuedOn { get; private set; }

    /// <summary>Geçerlilik sonu; ruhsat gibi süresiz belgelerde null.</summary>
    public DateOnly? ExpiresOn { get; private set; }

    /// <summary>Belgenin taranmış hâli — <see cref="StoredFile"/> referansı.</summary>
    public Guid? FileId { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>Belge yenilendiğinde eskisi arşive düşer; geçmiş silinmez.</summary>
    public bool IsArchived { get; private set; }

    private ComplianceDocument() { }

    public static ComplianceDocument Create(
        DocumentHolderType holderType, Guid holderId, ComplianceDocumentType type,
        DateOnly issuedOn, DateOnly? expiresOn = null, string? documentNumber = null,
        string? issuingAuthority = null, Guid? fileId = null, string? notes = null)
    {
        if (expiresOn is { } expiry && expiry < issuedOn)
            throw new ArgumentException(
                "Geçerlilik sonu düzenleme tarihinden önce olamaz.", nameof(expiresOn));

        if (!AppliesTo(type, holderType))
            throw new ArgumentException(
                $"'{Label(type)}' belgesi {(holderType == DocumentHolderType.Vehicle ? "araca" : "sürücüye")} verilmez.",
                nameof(type));

        return new ComplianceDocument
        {
            PublicId = PublicIdGenerator.New("doc"),
            HolderType = holderType,
            HolderId = holderId,
            Type = type,
            IssuedOn = issuedOn,
            ExpiresOn = expiresOn,
            DocumentNumber = documentNumber?.Trim(),
            IssuingAuthority = issuingAuthority?.Trim(),
            FileId = fileId,
            Notes = notes?.Trim(),
        };
    }

    public void Update(
        DateOnly issuedOn, DateOnly? expiresOn, string? documentNumber,
        string? issuingAuthority, string? notes)
    {
        if (expiresOn is { } expiry && expiry < issuedOn)
            throw new ArgumentException(
                "Geçerlilik sonu düzenleme tarihinden önce olamaz.", nameof(expiresOn));

        IssuedOn = issuedOn;
        ExpiresOn = expiresOn;
        DocumentNumber = documentNumber?.Trim();
        IssuingAuthority = issuingAuthority?.Trim();
        Notes = notes?.Trim();
    }

    public void Archive() => IsArchived = true;
    public void AttachFile(Guid fileId) => FileId = fileId;

    /// <summary>Belge verilen günde geçerli mi. Süresiz belge daima geçerlidir.</summary>
    public bool IsValidOn(DateOnly date) =>
        !IsArchived && IssuedOn <= date && (ExpiresOn is null || ExpiresOn >= date);

    /// <summary>Kaç gün sonra dolacak; süresiz belgede null, dolmuşsa eksi.</summary>
    public int? DaysToExpiry(DateOnly today) =>
        ExpiresOn is { } expiry ? expiry.DayNumber - today.DayNumber : null;

    /// <summary>
    /// Belgenin yokluğu ya da süresinin dolması sefer başlatmayı engeller mi.
    ///
    /// <para>Kasko ve yeşil kart engellemez: biri isteğe bağlı, diğeri yalnızca yurt dışı
    /// seferinde gerekir. ADR belgeleri de tehlikeli madde taşınmıyorsa aranmaz.</para>
    /// </summary>
    public static bool IsBlocking(ComplianceDocumentType type) => type switch
    {
        ComplianceDocumentType.Inspection => true,
        ComplianceDocumentType.TrafficInsurance => true,
        ComplianceDocumentType.ExhaustEmission => true,
        ComplianceDocumentType.Registration => true,
        ComplianceDocumentType.AuthorityCertificate => true,
        ComplianceDocumentType.TachographCalibration => true,
        ComplianceDocumentType.DrivingLicence => true,
        ComplianceDocumentType.Src => true,
        ComplianceDocumentType.Psychotechnical => true,
        ComplianceDocumentType.HealthReport => true,
        _ => false,
    };

    /// <summary>Belge türü bu sahibe ait olabilir mi — sürücüye muayene belgesi verilmez.</summary>
    public static bool AppliesTo(ComplianceDocumentType type, DocumentHolderType holderType) =>
        holderType == DocumentHolderType.Vehicle ? (int)type < 20 : (int)type >= 20;

    /// <summary>Bir sahibin taşıması beklenen belge türleri.</summary>
    public static IReadOnlyList<ComplianceDocumentType> TypesFor(DocumentHolderType holderType) =>
        Enum.GetValues<ComplianceDocumentType>().Where(t => AppliesTo(t, holderType)).ToList();

    /// <summary>
    /// Dorsede aranmayan araç belgeleri. Dorsenin motoru yoktur: egzoz emisyonu ve
    /// takograf kalibrasyonu çekicinin belgeleridir. Dorseden bunları istemek, hiç
    /// alınamayacak bir belge yüzünden aracın sürekli "eksik" görünmesi demektir.
    /// </summary>
    private static readonly ComplianceDocumentType[] TractorOnly =
    [
        ComplianceDocumentType.ExhaustEmission,
        ComplianceDocumentType.TachographCalibration,
        ComplianceDocumentType.AuthorityCertificate,
    ];

    /// <summary>
    /// Belge türü bu araç türünde aranır mı. Dorse ayrı plakaya, ayrı muayeneye ve ayrı
    /// sigortaya tabidir; ama motora bağlı belgeleri yoktur.
    /// </summary>
    public static bool AppliesTo(ComplianceDocumentType type, VehicleUnitType unitType) =>
        AppliesTo(type, DocumentHolderType.Vehicle)
        && (unitType != VehicleUnitType.Trailer || !TractorOnly.Contains(type));

    /// <summary>Bir araç türünün taşıması beklenen belgeler.</summary>
    public static IReadOnlyList<ComplianceDocumentType> TypesFor(VehicleUnitType unitType) =>
        Enum.GetValues<ComplianceDocumentType>().Where(t => AppliesTo(t, unitType)).ToList();

    public static string Label(ComplianceDocumentType type) => type switch
    {
        ComplianceDocumentType.Inspection => "Araç muayenesi",
        ComplianceDocumentType.TrafficInsurance => "Zorunlu trafik sigortası",
        ComplianceDocumentType.CascoInsurance => "Kasko",
        ComplianceDocumentType.ExhaustEmission => "Egzoz emisyon ölçümü",
        ComplianceDocumentType.Registration => "Ruhsat",
        ComplianceDocumentType.AuthorityCertificate => "Yetki belgesi",
        ComplianceDocumentType.TachographCalibration => "Takograf kalibrasyonu",
        ComplianceDocumentType.AdrVehicleApproval => "ADR araç uygunluk belgesi",
        ComplianceDocumentType.GreenCard => "Yeşil kart",
        ComplianceDocumentType.DrivingLicence => "Sürücü belgesi",
        ComplianceDocumentType.Src => "SRC belgesi",
        ComplianceDocumentType.Psychotechnical => "Psikoteknik belgesi",
        ComplianceDocumentType.HealthReport => "Sağlık raporu",
        ComplianceDocumentType.AdrDriverTraining => "ADR şoför sertifikası",
        ComplianceDocumentType.Passport => "Pasaport",
        ComplianceDocumentType.Visa => "Vize",
        _ => type.ToString(),
    };

    /// <summary>
    /// Yaygın geçerlilik süreleri (ay) — yeni belge girilirken bitiş tarihi önerilir.
    /// Süresiz belgede null.
    /// </summary>
    public static int? DefaultValidityMonths(ComplianceDocumentType type) => type switch
    {
        ComplianceDocumentType.Inspection => 12,
        ComplianceDocumentType.TrafficInsurance => 12,
        ComplianceDocumentType.CascoInsurance => 12,
        ComplianceDocumentType.ExhaustEmission => 12,
        ComplianceDocumentType.Registration => null,
        ComplianceDocumentType.AuthorityCertificate => 60,
        ComplianceDocumentType.TachographCalibration => 24,
        ComplianceDocumentType.AdrVehicleApproval => 12,
        ComplianceDocumentType.GreenCard => 12,
        ComplianceDocumentType.DrivingLicence => 120,
        ComplianceDocumentType.Src => 60,
        ComplianceDocumentType.Psychotechnical => 60,
        ComplianceDocumentType.HealthReport => 24,
        ComplianceDocumentType.AdrDriverTraining => 60,
        ComplianceDocumentType.Passport => 120,
        ComplianceDocumentType.Visa => 12,
        _ => 12,
    };
}
