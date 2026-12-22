using Rota.Domain.Common;
using Rota.Domain.Packing;

namespace Rota.Domain.Entities;

/// <summary>
/// Sefer gideri türü.
///
/// <para><b>Yakıt burada yok:</b> yakıt <see cref="FuelReport"/> ile kaydedilir (odometre ve
/// tüketim takibi oradadır). İki yerde tutulsaydı kârlılık hesabı yakıtı çift sayardı.</para>
///
/// <para><see cref="Toll"/> ile <c>AccessorialType.Toll</c> karıştırılmamalı: burası <b>bizim
/// ödediğimiz</b> geçiş ücreti (gider), oradaki <b>müşteriye yansıttığımız</b> kalemdir (gelir).</para>
/// </summary>
public enum TripExpenseType
{
    /// <summary>Harcırah — sürücünün yol yemek ve günlük gideri.</summary>
    PerDiem = 0,

    /// <summary>Köprü, otoyol ve geçiş ücretleri (HGS/OGS).</summary>
    Toll = 1,

    /// <summary>Otopark ve park ücreti.</summary>
    Parking = 2,

    /// <summary>Konaklama — sürücünün yolda geceleme masrafı.</summary>
    Accommodation = 3,

    /// <summary>Trafik cezası.</summary>
    Fine = 4,

    /// <summary>Feribot ve gemi geçişi.</summary>
    Ferry = 5,

    /// <summary>Hamaliye — sefer sırasında ödenen yükleme/boşaltma bedeli.</summary>
    Handling = 6,

    /// <summary>Kantar, tartı, terminal ücreti.</summary>
    Terminal = 7,

    /// <summary>Yolda çıkan tamir/lastik gideri.</summary>
    Repair = 8,

    /// <summary>Diğer — açıklama zorunlu.</summary>
    Other = 99,
}

/// <summary>
/// Sefere bağlı fiili masraf kalemi. Sefer kârlılığının gider tarafını bu kalemler ve
/// <see cref="FuelReport"/> kayıtları oluşturur.
///
/// <para>Sistemde yakıt raporu vardı ama harcırah ve geçiş ücreti hiç tutulmuyordu; sefer
/// başına gelir-gider karşılaştırması da yoktu. Yani hangi güzergâhın zarar ettirdiği
/// bilinmiyordu.</para>
/// </summary>
public sealed class TripExpense : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Giderin ait olduğu sefer.</summary>
    public Guid ManifestId { get; private set; }

    public Guid? DriverId { get; private set; }
    public Guid? VehicleId { get; private set; }

    public TripExpenseType Type { get; private set; }

    public string Description { get; private set; } = null!;

    /// <summary>Tutar (kuruş).</summary>
    public long Amount { get; private set; }

    public string Currency { get; private set; } = "TRY";

    public DateTime IncurredAt { get; private set; }

    /// <summary>Fiş/fatura görseli — <see cref="StoredFile"/> referansı.</summary>
    public Guid? ReceiptFileId { get; private set; }

    /// <summary>
    /// Sürücü kendi cebinden ödediyse geri ödenecek. Harcırah avansından mahsup edilenler
    /// bu bayrağı taşımaz.
    /// </summary>
    public bool IsReimbursable { get; private set; }

    /// <summary>Sürücüye geri ödendi mi (cüzdan hareketi ya da elden).</summary>
    public bool IsReimbursed { get; private set; }

    public string? Notes { get; private set; }

    private TripExpense() { }

    public static TripExpense Create(
        Guid manifestId, TripExpenseType type, long amount, DateTime incurredAt,
        string? description = null, Guid? driverId = null, Guid? vehicleId = null,
        bool isReimbursable = false, Guid? receiptFileId = null,
        string currency = "TRY", string? notes = null)
    {
        if (amount < 0) throw new ArgumentException("Tutar negatif olamaz.", nameof(amount));

        return new TripExpense
        {
            PublicId = PublicIdGenerator.New("trip_exp"),
            ManifestId = manifestId,
            Type = type,
            Amount = amount,
            IncurredAt = incurredAt,
            Description = string.IsNullOrWhiteSpace(description) ? DefaultName(type) : description.Trim(),
            DriverId = driverId,
            VehicleId = vehicleId,
            IsReimbursable = isReimbursable,
            ReceiptFileId = receiptFileId,
            Currency = currency,
            Notes = notes?.Trim(),
        };
    }

    public void Update(long amount, string description, DateTime incurredAt, string? notes)
    {
        if (amount < 0) throw new ArgumentException("Tutar negatif olamaz.", nameof(amount));
        if (IsReimbursed)
            throw new InvalidOperationException("Geri ödemesi yapılmış gider değiştirilemez.");

        Amount = amount;
        Description = string.IsNullOrWhiteSpace(description) ? Description : description.Trim();
        IncurredAt = incurredAt;
        Notes = notes?.Trim();
    }

    public void AttachReceipt(Guid fileId) => ReceiptFileId = fileId;

    public void MarkReimbursed()
    {
        if (!IsReimbursable)
            throw new InvalidOperationException("Bu gider zaten şirket tarafından ödenmiş.");

        IsReimbursed = true;
    }

    public static string DefaultName(TripExpenseType type) => type switch
    {
        TripExpenseType.PerDiem => "Harcırah",
        TripExpenseType.Toll => "Köprü / otoyol geçişi",
        TripExpenseType.Parking => "Otopark",
        TripExpenseType.Accommodation => "Konaklama",
        TripExpenseType.Fine => "Trafik cezası",
        TripExpenseType.Ferry => "Feribot geçişi",
        TripExpenseType.Handling => "Hamaliye",
        TripExpenseType.Terminal => "Terminal / kantar",
        TripExpenseType.Repair => "Yolda tamir",
        _ => "Diğer gider",
    };
}

/// <summary>
/// Güzergâh bazlı standart maliyet — bir seferin <b>ne kadar tutması gerektiği</b>.
/// Gerçekleşenle karşılaştırılınca "bu sefer neden pahalıya patladı" sorusu cevaplanır.
///
/// <para>Türkiye'de nakliye şehirler arası çalışır; güzergâh bu yüzden şehir çifti olarak
/// tanımlanır. Araç tipi ayrımı şart: 40 tonluk tır ile panelvanın aynı hatta maliyeti
/// karşılaştırılamaz.</para>
/// </summary>
public sealed class StandardCost : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Kullanıcının girdiği hâl — ekranda ve raporda bu görünür.</summary>
    public string OriginCity { get; private set; } = null!;
    public string DestinationCity { get; private set; } = null!;

    /// <summary>
    /// Eşleştirme anahtarı: Türkçe harfler ASCII'ye indirgenmiş, küçük harfe çevrilmiş hâl.
    ///
    /// <para>Ayrı tutulmasının sebebi Türkçe'nin i/I sorunu: <c>"İstanbul".ToLowerInvariant()</c>
    /// noktalı İ'yi çevirmez, <c>ToLower("tr-TR")</c> ise "ISTANBUL"u "ıstanbul" yapar — iki
    /// yazım asla eşleşmez. Anahtar üretmek tek güvenilir yol.</para>
    /// </summary>
    public string OriginCityKey { get; private set; } = null!;
    public string DestinationCityKey { get; private set; } = null!;

    /// <summary>Araç gövde tipi — aynı hatta farklı araçların standardı farklıdır.</summary>
    public CargoBodyType? BodyType { get; private set; }

    public double StandardDistanceKm { get; private set; }

    /// <summary>Beklenen yakıt tüketimi (litre).</summary>
    public double StandardFuelLitres { get; private set; }

    /// <summary>Beklenen yakıt bedeli (kuruş) — motorin fiyatı değiştikçe güncellenir.</summary>
    public long StandardFuelCost { get; private set; }

    /// <summary>Beklenen köprü/otoyol gideri (kuruş).</summary>
    public long StandardTollCost { get; private set; }

    /// <summary>Beklenen sürücü gideri: harcırah + konaklama (kuruş).</summary>
    public long StandardDriverCost { get; private set; }

    /// <summary>Diğer beklenen giderler — amortisman, lastik, bakım payı (kuruş).</summary>
    public long StandardOtherCost { get; private set; }

    /// <summary>Hedeflenen navlun geliri (kuruş) — bu tutarın altına düşen sefer zarar eder.</summary>
    public long StandardRevenue { get; private set; }

    public bool IsActive { get; private set; } = true;
    public string? Notes { get; private set; }

    private StandardCost() { }

    public static StandardCost Create(
        string originCity, string destinationCity, double standardDistanceKm,
        CargoBodyType? bodyType = null, double standardFuelLitres = 0,
        long standardFuelCost = 0, long standardTollCost = 0, long standardDriverCost = 0,
        long standardOtherCost = 0, long standardRevenue = 0, string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(originCity);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationCity);
        if (standardDistanceKm < 0) throw new ArgumentException("Mesafe negatif olamaz.", nameof(standardDistanceKm));

        return new StandardCost
        {
            PublicId = PublicIdGenerator.New("std_cost"),
            OriginCity = originCity.Trim(),
            DestinationCity = destinationCity.Trim(),
            OriginCityKey = Normalize(originCity),
            DestinationCityKey = Normalize(destinationCity),
            BodyType = bodyType,
            StandardDistanceKm = standardDistanceKm,
            StandardFuelLitres = Math.Max(0, standardFuelLitres),
            StandardFuelCost = Math.Max(0, standardFuelCost),
            StandardTollCost = Math.Max(0, standardTollCost),
            StandardDriverCost = Math.Max(0, standardDriverCost),
            StandardOtherCost = Math.Max(0, standardOtherCost),
            StandardRevenue = Math.Max(0, standardRevenue),
            Notes = notes?.Trim(),
        };
    }

    /// <summary>
    /// Şehir adından eşleştirme anahtarı üretir: Türkçe harfler ASCII karşılığına indirgenir
    /// ve küçük harfe çevrilir. "İstanbul", "ISTANBUL" ve "istanbul" aynı anahtarı verir;
    /// "Şanlıurfa" → "sanliurfa".
    /// </summary>
    public static string Normalize(string city)
    {
        var buffer = new System.Text.StringBuilder(city.Length);

        foreach (var ch in city.Trim())
            buffer.Append(char.ToLowerInvariant(TurkishToAscii(ch)));

        return buffer.ToString();
    }

    private static char TurkishToAscii(char ch) => ch switch
    {
        'İ' or 'I' or 'ı' => 'i',
        'Ş' or 'ş' => 's',
        'Ğ' or 'ğ' => 'g',
        'Ü' or 'ü' => 'u',
        'Ö' or 'ö' => 'o',
        'Ç' or 'ç' => 'c',
        _ => ch,
    };

    public bool Matches(string? origin, string? destination, CargoBodyType? bodyType) =>
        origin is not null && destination is not null
        && OriginCityKey == Normalize(origin)
        && DestinationCityKey == Normalize(destination)
        && (BodyType is null || bodyType is null || BodyType == bodyType);

    /// <summary>Standart toplam maliyet (kuruş).</summary>
    public long StandardTotalCost =>
        StandardFuelCost + StandardTollCost + StandardDriverCost + StandardOtherCost;

    /// <summary>Standart kâr — hedef gelirden beklenen maliyetin düşülmesi.</summary>
    public long StandardProfit => StandardRevenue - StandardTotalCost;

    public void Update(
        double standardDistanceKm, double standardFuelLitres, long standardFuelCost,
        long standardTollCost, long standardDriverCost, long standardOtherCost,
        long standardRevenue, string? notes)
    {
        StandardDistanceKm = Math.Max(0, standardDistanceKm);
        StandardFuelLitres = Math.Max(0, standardFuelLitres);
        StandardFuelCost = Math.Max(0, standardFuelCost);
        StandardTollCost = Math.Max(0, standardTollCost);
        StandardDriverCost = Math.Max(0, standardDriverCost);
        StandardOtherCost = Math.Max(0, standardOtherCost);
        StandardRevenue = Math.Max(0, standardRevenue);
        Notes = notes?.Trim();
    }

    public void SetActive(bool active) => IsActive = active;
}
