using Rota.Domain.Common;
using Rota.Domain.Enums;

namespace Rota.Domain.Entities;

/// <summary>
/// Hizmet tarifesi (Fleetbase <c>ServiceRate</c>) — fiyatlandırma motorunun yapılandırması. Taşıma
/// ücretini <see cref="RateCalculationMethod"/>'a göre hesaplar; üzerine kapıda ödeme (COD) ve yoğun
/// saat ücreti eklenebilir. Tüm tutarlar <b>kuruş</b> (long). Kademeli ücretler <see cref="ServiceRateFee"/>,
/// koli ücretleri <see cref="ServiceRateParcelFee"/> ile. Şirkete bağlıdır.
/// </summary>
public sealed class ServiceRate : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string ServiceName { get; private set; } = null!;
    public string? ServiceType { get; private set; }
    public RateCalculationMethod RateCalculationMethod { get; private set; }

    public long? BaseFee { get; private set; }          // kuruş
    public long? PerUnitFee { get; private set; }        // kuruş / birim (mesafe ya da durak)
    public string? PerUnitType { get; private set; }     // mesafe için "km" | "m" | "mi"
    public double? MaxDistance { get; private set; }
    public string Currency { get; private set; } = "TRY";
    public int? EstimatedDays { get; private set; }

    // ── Kapıda ödeme (COD) ────────────────────────────────────────────────────
    public bool HasCodFee { get; private set; }
    public string? CodCalculationMethod { get; private set; }   // "flat" | "percent"
    public long? CodFlatFee { get; private set; }
    public double? CodPercent { get; private set; }

    // ── Yoğun saat ────────────────────────────────────────────────────────────
    public bool HasPeakHoursFee { get; private set; }
    public string? PeakHoursCalculationMethod { get; private set; }  // "flat" | "percent"
    public long? PeakHoursFlatFee { get; private set; }
    public double? PeakHoursPercent { get; private set; }
    public TimeOnly? PeakHoursStart { get; private set; }
    public TimeOnly? PeakHoursEnd { get; private set; }

    // ── Coğrafi kapsam ────────────────────────────────────────────────────────
    public Guid? ServiceAreaId { get; private set; }
    public Guid? ZoneId { get; private set; }
    public Guid? OrderConfigId { get; private set; }

    private ServiceRate() { }

    public static ServiceRate Create(
        string serviceName, RateCalculationMethod method, long? baseFee = null, long? perUnitFee = null,
        string? perUnitType = null, string currency = "TRY", string? serviceType = null,
        Guid? serviceAreaId = null, Guid? zoneId = null, Guid? orderConfigId = null, int? estimatedDays = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        return new ServiceRate
        {
            PublicId = PublicIdGenerator.New("rate"),
            ServiceName = serviceName.Trim(),
            ServiceType = serviceType?.Trim(),
            RateCalculationMethod = method,
            BaseFee = baseFee,
            PerUnitFee = perUnitFee,
            PerUnitType = perUnitType?.Trim().ToLowerInvariant() ?? "km",
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            ServiceAreaId = serviceAreaId,
            ZoneId = zoneId,
            OrderConfigId = orderConfigId,
            EstimatedDays = estimatedDays,
        };
    }

    /// <summary>
    /// Tarifenin fiyatlandırma çekirdeğini günceller.
    ///
    /// <para><b>Yerinde güncelleme, sürümleme değil.</b> Fiyat değişikliğinin geçmişi
    /// bozmaması gerekiyor ama bunun için ayrı sürüm kaydı tutmaya gerek yok:
    /// <see cref="ServiceQuote"/> hesapladığı tutarı kendi içinde saklıyor ("fiyatlı anlık
    /// görüntü"), yani verilmiş teklifler tarife değişse de tutarını koruyor. Kimin ne
    /// zaman değiştirdiği de denetim izinden geliyor (<see cref="IAuditTrial"/>).</para>
    ///
    /// <para>Güncelleme olmadığı için fiyat değiştirmenin tek yolu silip yeniden yaratmaktı;
    /// o da tarifeye bağlı kayıtların izini koparıyordu.</para>
    /// </summary>
    public void Update(
        string serviceName, RateCalculationMethod method, long? baseFee, long? perUnitFee,
        string? perUnitType, string? serviceType = null, int? estimatedDays = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        ServiceName = serviceName.Trim();
        RateCalculationMethod = method;
        BaseFee = baseFee;
        PerUnitFee = perUnitFee;
        PerUnitType = perUnitType?.Trim().ToLowerInvariant() ?? "km";
        ServiceType = serviceType?.Trim() ?? ServiceType;
        EstimatedDays = estimatedDays ?? EstimatedDays;
    }

    public void ConfigureCod(string calculationMethod, long? flatFee, double? percent)
    {
        HasCodFee = true;
        CodCalculationMethod = calculationMethod.Trim().ToLowerInvariant();
        CodFlatFee = flatFee;
        CodPercent = percent;
    }

    /// <summary>
    /// Kapıda ödeme ücretini kaldırır.
    ///
    /// <para>Açma yolu vardı, kapatma yolu yoktu: bir kez tanımlanan COD ücreti tarifeden
    /// silinemiyordu. Tutarlar da sıfırlanıyor — yalnızca bayrağı indirmek, ücret yeniden
    /// açıldığında unutulmuş eski tutarın sessizce geri gelmesi demekti.</para>
    /// </summary>
    public void ClearCod()
    {
        HasCodFee = false;
        CodCalculationMethod = null;
        CodFlatFee = null;
        CodPercent = null;
    }

    /// <summary>Yoğun saat ücretini kaldırır; bkz. <see cref="ClearCod"/>.</summary>
    public void ClearPeakHours()
    {
        HasPeakHoursFee = false;
        PeakHoursCalculationMethod = null;
        PeakHoursFlatFee = null;
        PeakHoursPercent = null;
        PeakHoursStart = null;
        PeakHoursEnd = null;
    }

    public void ConfigurePeakHours(string calculationMethod, long? flatFee, double? percent, TimeOnly? start, TimeOnly? end)
    {
        HasPeakHoursFee = true;
        PeakHoursCalculationMethod = calculationMethod.Trim().ToLowerInvariant();
        PeakHoursFlatFee = flatFee;
        PeakHoursPercent = percent;
        PeakHoursStart = start;
        PeakHoursEnd = end;
    }

    /// <summary>
    /// Ücret yönteminin Türkçe karşılığı.
    ///
    /// <para>Karşılık yazılmadığı için DTO enum'u <c>ToString()</c> ile taşıyor ve ekranda
    /// "PerMeter", "FixedRate" gibi ham kodlar görünüyordu — uygulamanın geri kalanı
    /// Türkçeleştirilmişken burası atlanmıştı.</para>
    ///
    /// <para>Etiket yöntemin <b>ne yaptığını</b> söylüyor, adını çevirmiyor: operatörün
    /// tarife seçerken sorduğu soru "bu ücret neye göre değişiyor" — "MultiZoneDistance"
    /// harfi harfine çevrilse de bunu yanıtlamazdı.</para>
    /// </summary>
    public static string Label(RateCalculationMethod method) => method switch
    {
        RateCalculationMethod.FixedRate => "Sabit ücret",
        RateCalculationMethod.PerMeter => "Mesafeye göre",
        RateCalculationMethod.PerDrop => "Durağa göre",
        RateCalculationMethod.MultiZoneDistance => "Mesafe/bölge kademesi",
        RateCalculationMethod.Parcel => "Koli kademesi",
        RateCalculationMethod.Algorithm => "Özel hesap",
        RateCalculationMethod.FreightMatrix => "Navlun matrisi",
        _ => method.ToString(),
    };
}
