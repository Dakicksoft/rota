using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Ek hizmet ücreti türü. Nakliyecinin kârı çoğu zaman ana navlunda değil bu kalemlerdedir —
/// bekleme, ekstra durak ve hamaliye sözleşmeye yazılmazsa tahsil edilemez.
/// </summary>
public enum AccessorialType
{
    /// <summary>Bekleme — aracın yükleme/boşaltma noktasında ücretsiz süreyi aşan bekleyişi.</summary>
    Detention = 0,

    /// <summary>Hamaliye (yükleme) — yükün araca elle taşınması.</summary>
    Loading = 1,

    /// <summary>Hamaliye (boşaltma).</summary>
    Unloading = 2,

    /// <summary>Ekstra durak — sözleşmedeki durak sayısını aşan her nokta.</summary>
    ExtraStop = 3,

    /// <summary>Branda/çadır — açık kasada yükün örtülmesi.</summary>
    Tarp = 4,

    /// <summary>Tehlikeli madde (ADR) taşıma farkı.</summary>
    Hazmat = 5,

    /// <summary>Frigo çalıştırma — soğutma ünitesinin yakıt ve amortismanı.</summary>
    Reefer = 6,

    /// <summary>Konaklama — sürücünün yolda geceleme zorunluluğu.</summary>
    Layover = 7,

    /// <summary>Araç gitti iş iptal (TONU) — araç çağrıldı, yükleme yapılmadı.</summary>
    CancelledOnArrival = 8,

    /// <summary>Kantar/tartı ücreti.</summary>
    Weighing = 9,

    /// <summary>Refakat/eskort — gabari dışı yükte zorunlu.</summary>
    Escort = 10,

    /// <summary>Ardiye — malın depoda bekletilmesi.</summary>
    Storage = 11,

    /// <summary>Yeniden teslim — alıcı bulunamadığı için ikinci sefer.</summary>
    Redelivery = 12,

    /// <summary>Temizlik — kasa yıkama/dezenfeksiyon.</summary>
    Cleaning = 13,

    /// <summary>Köprü, otoyol ve geçiş ücretleri (HGS/OGS).</summary>
    Toll = 14,

    /// <summary>Diğer — açıklama zorunlu.</summary>
    Other = 99,
}

/// <summary>Ücretin hangi tarafla ilişkili olduğu.</summary>
public enum ChargeParty
{
    /// <summary>Müşteriden tahsil edilir — gelir.</summary>
    Customer = 0,

    /// <summary>Taşıyıcıya (taşerona) ödenir — gider.</summary>
    Carrier = 1,

    /// <summary>Şirketin kendi üstlendiği masraf — ne fatura edilir ne yansıtılır.</summary>
    Internal = 2,
}

/// <summary>
/// Ek hizmet tarifesi — şirketin fiyat listesi. Bir siparişe ücret eklenirken buradan
/// birim fiyat ve ücretsiz süre okunur; tarife yoksa tutar elle girilir.
///
/// <para><b>Ücretsiz süre (<see cref="FreeUnits"/>):</b> bekleme ücretinde kritik — ilk N
/// dakika/saat ücretsizdir, aşan kısım faturalanır. Diğer türlerde genelde sıfırdır.</para>
/// </summary>
public sealed class AccessorialTariff : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public AccessorialType Type { get; private set; }

    /// <summary>Ekranda ve faturada görünen ad; boşsa türün varsayılan adı kullanılır.</summary>
    public string Name { get; private set; } = null!;

    /// <summary>Birim başına ücret (kuruş).</summary>
    public long UnitPrice { get; private set; }

    /// <summary>Birim: <c>hour</c>, <c>stop</c>, <c>item</c>, <c>trip</c>, <c>kg</c>, <c>day</c>.</summary>
    public string Unit { get; private set; } = "trip";

    /// <summary>Ücretsiz birim sayısı — bekleme tarifesinde "ilk 2 saat bedava" bunu ifade eder.</summary>
    public decimal FreeUnits { get; private set; }

    /// <summary>Asgari ücret (kuruş) — hesaplanan tutar bunun altındaysa bu uygulanır.</summary>
    public long? MinimumCharge { get; private set; }

    /// <summary>Azami ücret (kuruş) — günlük bekleme tavanı gibi.</summary>
    public long? MaximumCharge { get; private set; }

    /// <summary>Yalnızca bu müşteriye özel tarife; boşsa şirketin genel tarifesi.</summary>
    public Guid? CustomerId { get; private set; }

    public bool IsActive { get; private set; } = true;
    public string? Notes { get; private set; }

    private AccessorialTariff() { }

    public static AccessorialTariff Create(
        AccessorialType type, long unitPrice, string? unit = null, string? name = null,
        decimal freeUnits = 0, long? minimumCharge = null, long? maximumCharge = null,
        Guid? customerId = null, string? notes = null)
    {
        if (unitPrice < 0) throw new ArgumentException("Birim fiyat negatif olamaz.", nameof(unitPrice));
        if (freeUnits < 0) throw new ArgumentException("Ücretsiz süre negatif olamaz.", nameof(freeUnits));

        return new AccessorialTariff
        {
            PublicId = PublicIdGenerator.New("acc_tariff"),
            Type = type,
            Name = string.IsNullOrWhiteSpace(name) ? DefaultName(type) : name.Trim(),
            UnitPrice = unitPrice,
            Unit = string.IsNullOrWhiteSpace(unit) ? DefaultUnit(type) : unit.Trim().ToLowerInvariant(),
            FreeUnits = freeUnits,
            MinimumCharge = minimumCharge,
            MaximumCharge = maximumCharge,
            CustomerId = customerId,
            Notes = notes?.Trim(),
        };
    }

    public void Update(
        long unitPrice, string? unit, string? name, decimal freeUnits,
        long? minimumCharge, long? maximumCharge, string? notes)
    {
        if (unitPrice < 0) throw new ArgumentException("Birim fiyat negatif olamaz.", nameof(unitPrice));

        UnitPrice = unitPrice;
        Unit = string.IsNullOrWhiteSpace(unit) ? Unit : unit.Trim().ToLowerInvariant();
        Name = string.IsNullOrWhiteSpace(name) ? Name : name.Trim();
        FreeUnits = Math.Max(0, freeUnits);
        MinimumCharge = minimumCharge;
        MaximumCharge = maximumCharge;
        Notes = notes?.Trim();
    }

    public void SetActive(bool active) => IsActive = active;

    /// <summary>
    /// Verilen miktar için tutarı hesaplar (kuruş). Ücretsiz birimler düşülür, asgari ve
    /// azami sınırlar uygulanır.
    /// </summary>
    public long CalculateAmount(decimal quantity)
    {
        var billable = Math.Max(0, quantity - FreeUnits);
        var amount = (long)Math.Round(billable * UnitPrice, MidpointRounding.AwayFromZero);

        // Asgari ücret yalnızca faturalanabilir bir miktar varsa uygulanır — ücretsiz sürenin
        // içinde kalan bekleme için asgari ücret kesmek sözleşmeye aykırı olur.
        if (billable > 0 && MinimumCharge is { } min && amount < min) amount = min;
        if (MaximumCharge is { } max && amount > max) amount = max;

        return amount;
    }

    public static string DefaultName(AccessorialType type) => type switch
    {
        AccessorialType.Detention => "Bekleme ücreti",
        AccessorialType.Loading => "Yükleme (hamaliye)",
        AccessorialType.Unloading => "Boşaltma (hamaliye)",
        AccessorialType.ExtraStop => "Ekstra durak",
        AccessorialType.Tarp => "Branda",
        AccessorialType.Hazmat => "Tehlikeli madde (ADR) farkı",
        AccessorialType.Reefer => "Frigo çalıştırma",
        AccessorialType.Layover => "Konaklama",
        AccessorialType.CancelledOnArrival => "Araç gitti iş iptal",
        AccessorialType.Weighing => "Kantar ücreti",
        AccessorialType.Escort => "Refakat/eskort",
        AccessorialType.Storage => "Ardiye",
        AccessorialType.Redelivery => "Yeniden teslim",
        AccessorialType.Cleaning => "Kasa temizliği",
        AccessorialType.Toll => "Köprü ve otoyol geçişi",
        _ => "Ek hizmet",
    };

    private static string DefaultUnit(AccessorialType type) => type switch
    {
        AccessorialType.Detention or AccessorialType.Reefer => "hour",
        AccessorialType.ExtraStop => "stop",
        AccessorialType.Loading or AccessorialType.Unloading => "item",
        AccessorialType.Storage or AccessorialType.Layover => "day",
        _ => "trip",
    };
}

/// <summary>
/// Bir siparişe eklenen fiili ek ücret. Tarifeden türetilebilir ya da elle girilebilir;
/// her iki durumda da tutar burada <b>dondurulur</b> — tarife sonradan değişse bile
/// siparişin faturası değişmez.
/// </summary>
public sealed class OrderCharge : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid OrderId { get; private set; }

    /// <summary>Ücret bir durakta doğduysa (bekleme, ekstra durak) o durak.</summary>
    public Guid? WaypointId { get; private set; }

    public AccessorialType Type { get; private set; }
    public ChargeParty Party { get; private set; } = ChargeParty.Customer;

    public string Description { get; private set; } = null!;

    public decimal Quantity { get; private set; }
    public string Unit { get; private set; } = "trip";

    /// <summary>Birim fiyat (kuruş) — tarifeden kopyalanır.</summary>
    public long UnitPrice { get; private set; }

    /// <summary>Toplam tutar (kuruş). Ücretsiz süre düşülmüş, sınırlar uygulanmış hâli.</summary>
    public long Amount { get; private set; }

    /// <summary>Kaynak tarife — silinse bile ücret ayakta kalsın diye gevşek referans.</summary>
    public Guid? TariffId { get; private set; }

    /// <summary>Sistem mi hesapladı (bekleme süresinden) yoksa operatör mü ekledi.</summary>
    public bool IsAutomatic { get; private set; }

    /// <summary>Faturaya girecek mi — operatör tartışmalı kalemi faturadan çıkarabilir.</summary>
    public bool IsBillable { get; private set; } = true;

    /// <summary>Faturalandığı belge; henüz faturalanmadıysa null.</summary>
    public Guid? InvoiceId { get; private set; }

    public string? Notes { get; private set; }

    private OrderCharge() { }

    public static OrderCharge Create(
        Guid orderId, AccessorialType type, decimal quantity, long unitPrice, long amount,
        string? unit = null, string? description = null, ChargeParty party = ChargeParty.Customer,
        Guid? waypointId = null, Guid? tariffId = null, bool isAutomatic = false, string? notes = null)
    {
        if (quantity < 0) throw new ArgumentException("Miktar negatif olamaz.", nameof(quantity));
        if (amount < 0) throw new ArgumentException("Tutar negatif olamaz.", nameof(amount));

        return new OrderCharge
        {
            PublicId = PublicIdGenerator.New("charge"),
            OrderId = orderId,
            WaypointId = waypointId,
            Type = type,
            Party = party,
            Description = string.IsNullOrWhiteSpace(description)
                ? AccessorialTariff.DefaultName(type)
                : description.Trim(),
            Quantity = quantity,
            Unit = string.IsNullOrWhiteSpace(unit) ? "trip" : unit.Trim().ToLowerInvariant(),
            UnitPrice = unitPrice,
            Amount = amount,
            TariffId = tariffId,
            IsAutomatic = isAutomatic,
            Notes = notes?.Trim(),
        };
    }

    /// <summary>Tarifeden ücret üretir — tutarı tarife hesaplar, burada dondurulur.</summary>
    public static OrderCharge FromTariff(
        Guid orderId, AccessorialTariff tariff, decimal quantity,
        Guid? waypointId = null, bool isAutomatic = false, string? notes = null) =>
        Create(orderId, tariff.Type, quantity, tariff.UnitPrice, tariff.CalculateAmount(quantity),
            tariff.Unit, tariff.Name, ChargeParty.Customer, waypointId, tariff.Id, isAutomatic, notes);

    public void SetBillable(bool billable)
    {
        EnsureNotInvoiced();
        IsBillable = billable;
    }

    public void UpdateAmount(decimal quantity, long unitPrice, long amount, string? notes = null)
    {
        EnsureNotInvoiced();
        if (quantity < 0 || amount < 0) throw new ArgumentException("Miktar ve tutar negatif olamaz.");

        Quantity = quantity;
        UnitPrice = unitPrice;
        Amount = amount;
        if (notes is not null) Notes = notes.Trim();

        // Operatör dokununca kalem artık otomatik sayılmaz — yeniden hesaplama üzerine yazmasın.
        IsAutomatic = false;
    }

    public void AttachInvoice(Guid invoiceId)
    {
        EnsureNotInvoiced();
        InvoiceId = invoiceId;
    }

    private void EnsureNotInvoiced()
    {
        if (InvoiceId is not null)
            throw new InvalidOperationException("Faturalanmış ücret kalemi değiştirilemez.");
    }
}
