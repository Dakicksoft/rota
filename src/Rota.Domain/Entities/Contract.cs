using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Sözleşmenin karşı tarafı.</summary>
public enum ContractKind
{
    /// <summary>Müşteri sözleşmesi — biz taşıyoruz, o ödüyor.</summary>
    Customer = 0,

    /// <summary>Taşıyıcı sözleşmesi — o taşıyor, biz ödüyoruz.</summary>
    Carrier = 1,
}

/// <summary>Sözleşmenin durumu.</summary>
public enum ContractStatus
{
    /// <summary>Hazırlanıyor, imzalanmadı.</summary>
    Draft = 0,

    /// <summary>Yürürlükte.</summary>
    Active = 1,

    /// <summary>Süresi doldu.</summary>
    Expired = 2,

    /// <summary>Süresinden önce feshedildi.</summary>
    Terminated = 3,
}

/// <summary>
/// Sözleşmede pazarlıkla belirlenen ve operasyonu bağlayan tek bir şart.
/// </summary>
public enum ContractTermType
{
    /// <summary>Ödeme vadesi (gün).</summary>
    PaymentTermDays = 0,

    /// <summary>Yakıt farkı eşiği — bu oranı aşan değişimde zam uygulanır (binde).</summary>
    FuelEscalationThreshold = 1,

    /// <summary>Ücretsiz bekleme süresi (dakika); sonrası demuraj.</summary>
    FreeWaitingMinutes = 2,

    /// <summary>Bekleme (demuraj) saat ücreti (kuruş).</summary>
    DemurrageHourlyRate = 3,

    /// <summary>Aylık asgari yük taahhüdü (sefer adedi).</summary>
    MinimumMonthlyLoads = 4,

    /// <summary>Gecikme cezası — sefer başına (kuruş).</summary>
    LatePenaltyPerTrip = 5,

    /// <summary>Azami hasar sorumluluğu (kuruş).</summary>
    LiabilityCap = 6,

    /// <summary>Fesih bildirim süresi (gün).</summary>
    NoticePeriodDays = 7,
}

/// <summary>
/// Müşteri ya da taşıyıcı sözleşmesi.
///
/// <para><b>Neden gerekli:</b> fiyat tarifesi vardı ama tarifenin hangi sözleşmeye,
/// hangi tarihe kadar ve hangi şartlarla bağlı olduğu hiçbir yerde yazmıyordu. Süresi
/// dolmuş sözleşmenin fiyatıyla taşımaya devam etmek en sık rastlanan gelir kaybıdır;
/// ücretsiz bekleme süresi bilinmediği için demuraj hiç faturalanmaz.</para>
///
/// <para>Sözleşme fiyat tarifesine (<see cref="FreightTariff"/>) bağlanır: tarife
/// "kaç lira", sözleşme "kime, ne zamana kadar, hangi şartla" sorusunu yanıtlar.</para>
/// </summary>
public sealed class Contract : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Sözleşme numarası (<c>SZL-2026-0001</c>).</summary>
    public string Number { get; private set; } = null!;

    public string Title { get; private set; } = null!;
    public ContractKind Kind { get; private set; }

    /// <summary>Karşı taraf — müşteride <see cref="Contact"/>, taşıyıcıda <see cref="Vendor"/>.</summary>
    public Guid PartyId { get; private set; }
    public string PartyName { get; private set; } = null!;

    public DateOnly StartsOn { get; private set; }

    /// <summary>Bitiş; belirsiz süreli sözleşmede null.</summary>
    public DateOnly? EndsOn { get; private set; }

    /// <summary>
    /// Süre sonunda kendiliğinden uzar mı. Uzayan sözleşme fesih bildirimi verilmedikçe
    /// aynı şartlarla devam eder.
    /// </summary>
    public bool AutoRenews { get; private set; }

    /// <summary>Kendiliğinden uzama süresi (ay).</summary>
    public int RenewalMonths { get; private set; } = 12;

    public ContractStatus Status { get; private set; } = ContractStatus.Draft;

    /// <summary>Bağlı fiyat tarifesi — sözleşmenin fiyat eki.</summary>
    public Guid? FreightTariffId { get; private set; }

    public string Currency { get; private set; } = "TRY";

    /// <summary>İmzalı nüsha — <see cref="StoredFile"/> referansı.</summary>
    public Guid? FileId { get; private set; }

    public DateTime? SignedAt { get; private set; }
    public DateTime? TerminatedAt { get; private set; }
    public string? TerminationReason { get; private set; }

    public string? Notes { get; private set; }

    private Contract() { }

    public static Contract Create(
        string number, string title, ContractKind kind, Guid partyId, string partyName,
        DateOnly startsOn, DateOnly? endsOn = null, bool autoRenews = false,
        int renewalMonths = 12, Guid? freightTariffId = null, string currency = "TRY",
        string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(partyName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(renewalMonths);

        if (endsOn is { } end && end < startsOn)
            throw new ArgumentException("Bitiş tarihi başlangıçtan önce olamaz.", nameof(endsOn));

        if (autoRenews && endsOn is null)
            throw new ArgumentException(
                "Belirsiz süreli sözleşme kendiliğinden uzamaz.", nameof(autoRenews));

        return new Contract
        {
            PublicId = PublicIdGenerator.New("contract"),
            Number = number.Trim(),
            Title = title.Trim(),
            Kind = kind,
            PartyId = partyId,
            PartyName = partyName.Trim(),
            StartsOn = startsOn,
            EndsOn = endsOn,
            AutoRenews = autoRenews,
            RenewalMonths = renewalMonths,
            FreightTariffId = freightTariffId,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            Notes = notes?.Trim(),
        };
    }

    public bool Activate(DateTime at)
    {
        if (Status != ContractStatus.Draft) return false;

        Status = ContractStatus.Active;
        SignedAt = at;
        return true;
    }

    /// <summary>
    /// Kendiliğinden uzatır. Yalnızca yürürlükteki ve uzama şartı olan sözleşmede çalışır;
    /// yeni bitiş eskisinin üzerine eklenir.
    /// </summary>
    public bool Renew()
    {
        if (!AutoRenews || EndsOn is not { } end) return false;
        if (Status is not (ContractStatus.Active or ContractStatus.Expired)) return false;

        EndsOn = end.AddMonths(RenewalMonths);
        Status = ContractStatus.Active;
        return true;
    }

    public bool Expire(DateOnly today)
    {
        if (Status != ContractStatus.Active) return false;
        if (EndsOn is not { } end || end >= today) return false;

        Status = ContractStatus.Expired;
        return true;
    }

    public bool Terminate(string reason, DateTime at)
    {
        if (Status is ContractStatus.Terminated) return false;

        Status = ContractStatus.Terminated;
        TerminatedAt = at;
        TerminationReason = string.IsNullOrWhiteSpace(reason) ? "Gerekçe belirtilmedi." : reason.Trim();
        return true;
    }

    public void AttachFile(Guid fileId) => FileId = fileId;
    public void AttachTariff(Guid tariffId) => FreightTariffId = tariffId;

    /// <summary>Verilen günde yürürlükte mi — fiyat uygulanırken sorulan asıl soru.</summary>
    public bool IsEffectiveOn(DateOnly date) =>
        Status == ContractStatus.Active && StartsOn <= date && (EndsOn is null || EndsOn >= date);

    /// <summary>Bitişe kalan gün; belirsiz sürelide null, geçmişse eksi.</summary>
    public int? DaysToExpiry(DateOnly today) =>
        EndsOn is { } end ? end.DayNumber - today.DayNumber : null;

    /// <summary>
    /// Fesih bildirimi için son gün. Bildirim süresi geçtikten sonra sözleşme
    /// kendiliğinden uzar ve bir dönem daha bağlayıcı olur — asıl kaçırılan tarih budur.
    /// </summary>
    public DateOnly? NoticeDeadline(int noticePeriodDays) =>
        AutoRenews && EndsOn is { } end ? end.AddDays(-Math.Max(0, noticePeriodDays)) : null;

    public static string Label(ContractStatus status) => status switch
    {
        ContractStatus.Draft => "Taslak",
        ContractStatus.Active => "Yürürlükte",
        ContractStatus.Expired => "Süresi doldu",
        ContractStatus.Terminated => "Feshedildi",
        _ => status.ToString(),
    };

    public static string Label(ContractKind kind) => kind switch
    {
        ContractKind.Customer => "Müşteri sözleşmesi",
        ContractKind.Carrier => "Taşıyıcı sözleşmesi",
        _ => kind.ToString(),
    };

    public static string Label(ContractTermType type) => type switch
    {
        ContractTermType.PaymentTermDays => "Ödeme vadesi (gün)",
        ContractTermType.FuelEscalationThreshold => "Yakıt farkı eşiği (binde)",
        ContractTermType.FreeWaitingMinutes => "Ücretsiz bekleme (dakika)",
        ContractTermType.DemurrageHourlyRate => "Demuraj saat ücreti",
        ContractTermType.MinimumMonthlyLoads => "Aylık asgari yük (sefer)",
        ContractTermType.LatePenaltyPerTrip => "Sefer başına gecikme cezası",
        ContractTermType.LiabilityCap => "Azami hasar sorumluluğu",
        ContractTermType.NoticePeriodDays => "Fesih bildirim süresi (gün)",
        _ => type.ToString(),
    };

    /// <summary>Şartın değeri para mı — ekranda kuruş olarak biçimlenir.</summary>
    public static bool IsMonetary(ContractTermType type) =>
        type is ContractTermType.DemurrageHourlyRate
            or ContractTermType.LatePenaltyPerTrip
            or ContractTermType.LiabilityCap;
}

/// <summary>
/// Sözleşmenin tek bir sayısal şartı.
///
/// <para>Şartlar ayrı satırlarda tutulur çünkü her sözleşmede aynı şartlar bulunmaz;
/// sabit sütunlar çoğu sözleşmede boş kalırdı ve yeni bir şart tipi eklemek göç
/// gerektirirdi.</para>
/// </summary>
public sealed class ContractTerm : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid ContractId { get; private set; }

    public ContractTermType Type { get; private set; }

    /// <summary>Şartın değeri — para ise kuruş, süre ise dakika/gün, oran ise binde.</summary>
    public long Value { get; private set; }

    public string? Notes { get; private set; }

    private ContractTerm() { }

    public static ContractTerm Create(
        Guid contractId, ContractTermType type, long value, string? notes = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);

        return new ContractTerm
        {
            ContractId = contractId,
            Type = type,
            Value = value,
            Notes = notes?.Trim(),
        };
    }

    public void SetValue(long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        Value = value;
    }

    public string Label => Contract.Label(Type);
}
