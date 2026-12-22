using System.Globalization;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Navlunun neye göre ücretlendirileceği. Klasik TR nakliye tarifesinde komple işler
/// sevkiyat başına, parsiyel işler ton/desi/m³ başına yazılır.
/// </summary>
public enum FreightBasis
{
    /// <summary>Sevkiyat başına — komple işin götürü ücreti.</summary>
    Shipment = 0,

    /// <summary>Ton başına.</summary>
    Ton = 1,

    /// <summary>Metreküp başına.</summary>
    CubicMetre = 2,

    /// <summary>Desi başına (hacim-ağırlık, bölen 3000).</summary>
    Desi = 3,

    /// <summary>
    /// Ücrete esas kilogram — fiili ağırlık ile desiden büyüğü. TR parsiyel
    /// taşımacılığının yerleşik ölçüsü.
    /// </summary>
    ChargeableKg = 4,

    /// <summary>Palet başına.</summary>
    Pallet = 5,
}

/// <summary>
/// Navlun tarifesi — bir müşteriye (ya da genel olarak) belirli bir dönemde uygulanan
/// güzergâh fiyat listesi.
///
/// <para><b>Neden mevcut <see cref="ServiceRate"/> yetmiyor:</b> ServiceRate mesafeye ve
/// koli kademesine göre hesaplıyor. Türkiye'de nakliye tarifesi ise şehir çiftine yazılır:
/// "İstanbul → Ankara, komple, 10–15 t, 18.000 TL". Mesafe aynı olsa bile güzergâhın dolu
/// dönüş ihtimali fiyatı değiştirir; bu yüzden matris mesafeden türetilemez.</para>
/// </summary>
public sealed class FreightTariff : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string Currency { get; private set; } = "TRY";

    /// <summary>Müşteriye özel tarife; null ise genel liste fiyatı.</summary>
    public Guid? CustomerId { get; private set; }

    public DateOnly? ValidFrom { get; private set; }
    public DateOnly? ValidTo { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>
    /// Birden çok tarife eşleştiğinde büyük olan kazanır. Müşteriye özel tarifenin genel
    /// listenin önüne geçmesi bununla sağlanır.
    /// </summary>
    public int Priority { get; private set; }

    public string? Notes { get; private set; }

    private FreightTariff() { }

    public static FreightTariff Create(
        string name, string currency = "TRY", Guid? customerId = null,
        DateOnly? validFrom = null, DateOnly? validTo = null, int priority = 0, string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (validFrom is { } from && validTo is { } to && to < from)
            throw new ArgumentException("Tarife bitiş tarihi başlangıçtan önce olamaz.", nameof(validTo));

        return new FreightTariff
        {
            PublicId = PublicIdGenerator.New("ftar"),
            Name = name.Trim(),
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            CustomerId = customerId,
            ValidFrom = validFrom,
            ValidTo = validTo,
            // Müşteriye özel tarife, öncelik verilmediyse genel listenin önünde olmalı.
            Priority = priority != 0 ? priority : customerId is not null ? 100 : 0,
            Notes = notes?.Trim(),
        };
    }

    public void Update(
        string name, string currency, DateOnly? validFrom, DateOnly? validTo,
        int priority, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (validFrom is { } from && validTo is { } to && to < from)
            throw new ArgumentException("Tarife bitiş tarihi başlangıçtan önce olamaz.", nameof(validTo));

        Name = name.Trim();
        Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant();
        ValidFrom = validFrom;
        ValidTo = validTo;
        Priority = priority;
        Notes = notes?.Trim();
    }

    public void SetActive(bool active) => IsActive = active;

    /// <summary>Verilen günde yürürlükte mi?</summary>
    public bool IsEffectiveOn(DateOnly date) =>
        IsActive
        && (ValidFrom is null || date >= ValidFrom)
        && (ValidTo is null || date <= ValidTo);
}

/// <summary>
/// Tarifedeki tek güzergâh satırı: kalkış–varış çifti, taşıma modu ve ücret esası.
/// Kademeler (<see cref="FreightBracket"/>) buna bağlanır.
/// </summary>
public sealed class FreightLane : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    /// <summary>Tüm illeri kapsayan joker.</summary>
    public const string AnyCity = "*";

    public Guid CompanyId { get; set; }
    public Guid TariffId { get; private set; }

    /// <summary>Normalleştirilmiş kalkış ili; <see cref="AnyCity"/> tüm illeri kapsar.</summary>
    public string OriginCity { get; private set; } = AnyCity;

    public string DestinationCity { get; private set; } = AnyCity;

    /// <summary>Yalnızca bu moda uygulanır; null ise mod ayrımı yapılmaz.</summary>
    public TransportMode? Mode { get; private set; }

    public FreightBasis Basis { get; private set; } = FreightBasis.Shipment;

    /// <summary>
    /// Asgari ücret (kuruş). Parsiyel tarifelerin ayrılmaz parçası: 80 kiloluk yükü ton
    /// fiyatıyla çarpmak aracın masrafını karşılamaz.
    /// </summary>
    public long MinimumCharge { get; private set; }

    public int? TransitDays { get; private set; }
    public string? Notes { get; private set; }

    private FreightLane() { }

    public static FreightLane Create(
        Guid tariffId, string? originCity, string? destinationCity,
        FreightBasis basis = FreightBasis.Shipment, TransportMode? mode = null,
        long minimumCharge = 0, int? transitDays = null, string? notes = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minimumCharge);

        return new FreightLane
        {
            TariffId = tariffId,
            OriginCity = NormalizeCity(originCity),
            DestinationCity = NormalizeCity(destinationCity),
            Basis = basis,
            Mode = mode,
            MinimumCharge = minimumCharge,
            TransitDays = transitDays,
            Notes = notes?.Trim(),
        };
    }

    public void Update(
        string? originCity, string? destinationCity, FreightBasis basis, TransportMode? mode,
        long minimumCharge, int? transitDays, string? notes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minimumCharge);

        OriginCity = NormalizeCity(originCity);
        DestinationCity = NormalizeCity(destinationCity);
        Basis = basis;
        Mode = mode;
        MinimumCharge = minimumCharge;
        TransitDays = transitDays;
        Notes = notes?.Trim();
    }

    /// <summary>
    /// İl adını karşılaştırılabilir hâle getirir: boşluklar kırpılır, Türkçe kurallara göre
    /// büyütülür ve aksan işaretleri sadeleştirilir.
    ///
    /// <para><b>Neden gerekli:</b> "İstanbul", "istanbul", "ISTANBUL" ve "Istanbul" aynı ildir
    /// ama .NET'in varsayılan büyütmesi noktalı/noktasız i ayrımında Türkçe dışı sonuç verir —
    /// tarife eşleşmezse fatura yanlış çıkar.</para>
    /// </summary>
    public static string NormalizeCity(string? city)
    {
        if (string.IsNullOrWhiteSpace(city)) return AnyCity;

        var trimmed = city.Trim();
        if (trimmed == AnyCity) return AnyCity;

        var turkish = CultureInfo.GetCultureInfo("tr-TR");
        var upper = trimmed.ToUpper(turkish);

        // Aksanı sadeleştir: kullanıcı "Şanlıurfa" da yazabilir "SANLIURFA" da.
        return new string(upper.Select(c => c switch
        {
            'İ' or 'I' => 'I',
            'Ş' => 'S',
            'Ğ' => 'G',
            'Ü' => 'U',
            'Ö' => 'O',
            'Ç' => 'C',
            _ => c,
        }).ToArray());
    }

    public bool IsWildcardOrigin => OriginCity == AnyCity;
    public bool IsWildcardDestination => DestinationCity == AnyCity;
}

/// <summary>
/// Güzergâhın miktar kademesi: "10–15 ton arası ton başına 1.200 TL" ya da
/// "10–15 ton arası götürü 18.000 TL".
/// </summary>
public sealed class FreightBracket : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid LaneId { get; private set; }

    /// <summary>Kademenin alt sınırı (dâhil), güzergâhın esas biriminde.</summary>
    public double MinQuantity { get; private set; }

    /// <summary>Üst sınır (dâhil); null ise üstü açık.</summary>
    public double? MaxQuantity { get; private set; }

    /// <summary>Birim başına ücret (kuruş). <see cref="FlatPrice"/> verilmişse yok sayılır.</summary>
    public long UnitPrice { get; private set; }

    /// <summary>
    /// Kademe götürü ücreti (kuruş). Komple işlerde tarife böyle yazılır: tonaj aralığına
    /// tek fiyat, miktarla çarpılmaz.
    /// </summary>
    public long? FlatPrice { get; private set; }

    private FreightBracket() { }

    public static FreightBracket Create(
        Guid laneId, double minQuantity, double? maxQuantity, long unitPrice, long? flatPrice = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minQuantity);
        ArgumentOutOfRangeException.ThrowIfNegative(unitPrice);

        if (maxQuantity is { } max && max < minQuantity)
            throw new ArgumentException("Kademe üst sınırı alt sınırdan küçük olamaz.", nameof(maxQuantity));

        if (flatPrice is { } flat)
            ArgumentOutOfRangeException.ThrowIfNegative(flat);

        if (unitPrice == 0 && flatPrice is null or 0)
            throw new ArgumentException("Kademede birim ücret ya da götürü ücret bulunmalı.", nameof(unitPrice));

        return new FreightBracket
        {
            LaneId = laneId,
            MinQuantity = minQuantity,
            MaxQuantity = maxQuantity,
            UnitPrice = unitPrice,
            FlatPrice = flatPrice,
        };
    }

    public void Update(double minQuantity, double? maxQuantity, long unitPrice, long? flatPrice)
    {
        var replacement = Create(LaneId, minQuantity, maxQuantity, unitPrice, flatPrice);

        MinQuantity = replacement.MinQuantity;
        MaxQuantity = replacement.MaxQuantity;
        UnitPrice = replacement.UnitPrice;
        FlatPrice = replacement.FlatPrice;
    }

    public bool Covers(double quantity) =>
        quantity >= MinQuantity && (MaxQuantity is null || quantity <= MaxQuantity);

    /// <summary>Kademenin bu miktar için ürettiği tutar (kuruş, asgari ücret uygulanmadan).</summary>
    public long PriceFor(double quantity) =>
        FlatPrice is { } flat and > 0
            ? flat
            : (long)Math.Round(UnitPrice * Math.Max(0, quantity), MidpointRounding.AwayFromZero);
}
