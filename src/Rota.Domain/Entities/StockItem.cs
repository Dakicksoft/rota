using Rota.Domain.Common;
using Rota.Domain.Inventory;

namespace Rota.Domain.Entities;

/// <summary>Stok kartının türü — muhasebe hesabını belirler.</summary>
public enum StockCategory
{
    /// <summary>Yedek parça — filo bakımında kullanılır.</summary>
    SparePart = 0,

    /// <summary>Lastik.</summary>
    Tyre = 1,

    /// <summary>Akaryakıt ve madeni yağ.</summary>
    Fuel = 2,

    /// <summary>Ambalaj ve paketleme malzemesi.</summary>
    Packaging = 3,

    /// <summary>Sarf malzemesi, kırtasiye.</summary>
    Consumable = 4,

    /// <summary>Müşteri malı — bizim değil, emanet.</summary>
    CustomerGoods = 5,
}

/// <summary>
/// Depo ya da depo içi lokasyon.
///
/// <para>Alt lokasyon (raf, koridor) üst depoya bağlanır; stok hem depo hem raf
/// düzeyinde izlenebilsin diye tek bir ağaç kullanılır.</para>
/// </summary>
public sealed class Warehouse : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Depo kodu (<c>MRK</c>, <c>MRK-A01</c>).</summary>
    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    /// <summary>Üst depo — raf ve bölmelerde dolu.</summary>
    public Guid? ParentId { get; private set; }

    /// <summary>Adres kaydı — <see cref="Place"/> referansı.</summary>
    public Guid? PlaceId { get; private set; }

    public bool IsActive { get; private set; } = true;
    public string? Notes { get; private set; }

    private Warehouse() { }

    public static Warehouse Create(
        string code, string name, Guid? parentId = null, Guid? placeId = null,
        string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new Warehouse
        {
            PublicId = PublicIdGenerator.New("wh"),
            Code = code.Trim().ToUpperInvariant(),
            Name = name.Trim(),
            ParentId = parentId,
            PlaceId = placeId,
            Notes = notes?.Trim(),
        };
    }

    public void Update(string name, Guid? placeId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        PlaceId = placeId;
        Notes = notes?.Trim();
    }

    public void SetActive(bool active) => IsActive = active;
}

/// <summary>
/// Stok kartı.
///
/// <para><b>Neden gerekli:</b> filo bakımı yedek parça ve lastikle yapılır ama bunların
/// nerede, ne kadar ve hangi maliyetle durduğu hiçbir yerde yazmıyordu. Alınan parça
/// doğrudan giderleşirse hem depodaki değer bilançoda görünmez hem de aynı parça iki kez
/// sipariş edilir.</para>
/// </summary>
public sealed class StockItem : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial, IVersioned
{
    /// <summary>
    /// İyimser kilit sürümü. Kaydetme sırasında interceptor artırır; iki eşzamanlı
    /// güncellemeden ikincisi <c>DbUpdateConcurrencyException</c> alır ve sessizce
    /// üzerine yazamaz.
    /// </summary>
    public int Version { get; set; }

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Stok kodu — şirket içinde tekil.</summary>
    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public StockCategory Category { get; private set; }

    /// <summary>Ölçü birimi (adet, kg, lt).</summary>
    public string Unit { get; private set; } = "adet";

    /// <summary>Toplam miktar (binde) — tüm depoların toplamı.</summary>
    public long Quantity { get; private set; }

    /// <summary>Toplam değer (kuruş).</summary>
    public long TotalValue { get; private set; }

    /// <summary>Kritik seviye (binde); altına düşünce uyarı verilir.</summary>
    public long? ReorderLevel { get; private set; }

    /// <summary>Varsayılan tedarikçi — sipariş önerisinde kullanılır.</summary>
    public Guid? PreferredVendorId { get; private set; }

    public string? Barcode { get; private set; }
    public bool IsActive { get; private set; } = true;
    public string? Notes { get; private set; }

    private StockItem() { }

    public static StockItem Create(
        string code, string name, StockCategory category, string unit = "adet",
        long? reorderLevel = null, Guid? preferredVendorId = null, string? barcode = null,
        string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (reorderLevel is { } level) ArgumentOutOfRangeException.ThrowIfNegative(level);

        return new StockItem
        {
            PublicId = PublicIdGenerator.New("stock"),
            Code = code.Trim().ToUpperInvariant(),
            Name = name.Trim(),
            Category = category,
            Unit = string.IsNullOrWhiteSpace(unit) ? "adet" : unit.Trim(),
            ReorderLevel = reorderLevel,
            PreferredVendorId = preferredVendorId,
            Barcode = barcode?.Trim(),
            Notes = notes?.Trim(),
        };
    }

    public void Update(string name, string unit, long? reorderLevel, Guid? preferredVendorId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Name = name.Trim();
        Unit = string.IsNullOrWhiteSpace(unit) ? Unit : unit.Trim();
        ReorderLevel = reorderLevel;
        PreferredVendorId = preferredVendorId;
    }

    public void SetActive(bool active) => IsActive = active;

    /// <summary>Toplam pozisyonu değerleme motorunun beklediği biçimde döndürür.</summary>
    public StockPosition Position => new(Quantity, TotalValue);

    /// <summary>Hareketin etkisini karta işler.</summary>
    public void Apply(StockEffect effect)
    {
        Quantity = effect.After.Quantity;
        TotalValue = effect.After.TotalValue;
    }

    /// <summary>Ağırlıklı ortalama birim maliyet (kuruş).</summary>
    public long UnitCost => Position.UnitCost;

    /// <summary>Kritik seviyenin altında mı — sipariş uyarısı.</summary>
    public bool NeedsReorder => ReorderLevel is { } level && Quantity <= level;

    /// <summary>
    /// Stoğun izlendiği Tekdüzen hesabı. Müşteri malı bizim varlığımız değildir; emanet
    /// mal bilançoya girmez, nazım hesapta izlenir.
    /// </summary>
    public string LedgerAccountCode => Category switch
    {
        StockCategory.CustomerGoods => ChartOfAccounts.OtherReceivables,
        _ => ChartOfAccounts.Merchandise,
    };

    /// <summary>Çıkışın giderleşeceği hesap.</summary>
    public string ExpenseAccountCode => Category switch
    {
        StockCategory.SparePart or StockCategory.Tyre or StockCategory.Fuel
            => ChartOfAccounts.ServiceCost,
        _ => ChartOfAccounts.AdminExpenses,
    };

    public static string Label(StockCategory category) => category switch
    {
        StockCategory.SparePart => "Yedek parça",
        StockCategory.Tyre => "Lastik",
        StockCategory.Fuel => "Akaryakıt ve yağ",
        StockCategory.Packaging => "Ambalaj",
        StockCategory.Consumable => "Sarf malzemesi",
        StockCategory.CustomerGoods => "Müşteri malı (emanet)",
        _ => category.ToString(),
    };
}

/// <summary>
/// Bir stok kaleminin bir depodaki miktarı. Kart toplamı taşır, bu kayıt dağılımı.
/// </summary>
public sealed class StockBalance : BaseAuditableEntity, ICompanyScoped, IVersioned
{
    /// <summary>
    /// İyimser kilit sürümü. Kaydetme sırasında interceptor artırır; iki eşzamanlı
    /// güncellemeden ikincisi <c>DbUpdateConcurrencyException</c> alır ve sessizce
    /// üzerine yazamaz.
    /// </summary>
    public int Version { get; set; }

    public Guid CompanyId { get; set; }
    public Guid StockItemId { get; private set; }
    public Guid WarehouseId { get; private set; }

    /// <summary>Miktar (binde).</summary>
    public long Quantity { get; private set; }

    private StockBalance() { }

    public static StockBalance Create(Guid stockItemId, Guid warehouseId, long quantity = 0) =>
        new() { StockItemId = stockItemId, WarehouseId = warehouseId, Quantity = quantity };

    /// <summary>Miktarı değiştirir; sonuç eksiye düşemez.</summary>
    public bool Adjust(long change)
    {
        if (Quantity + change < 0) return false;

        Quantity += change;
        return true;
    }
}

/// <summary>
/// Stok hareketi. Değiştirilmez: yanlış hareket ters kayıtla düzeltilir, çünkü ortalama
/// maliyet hareketlerin sırasına bağlıdır ve geçmişi düzenlemek sonraki tüm maliyetleri
/// bozar.
/// </summary>
public sealed class StockMovement : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid StockItemId { get; private set; }
    public Guid WarehouseId { get; private set; }

    public StockMovementType Type { get; private set; }

    /// <summary>İşaretli miktar (binde): artı giriş, eksi çıkış.</summary>
    public long Quantity { get; private set; }

    /// <summary>Hareketin birim maliyeti (kuruş).</summary>
    public long UnitCost { get; private set; }

    /// <summary>Hareketin toplam değeri (kuruş) — çıkışta eksi.</summary>
    public long Value { get; private set; }

    /// <summary>Hareket sonrası kart miktarı (binde) — geçmişe dönük izleme için.</summary>
    public long BalanceAfter { get; private set; }

    public DateOnly MovementDate { get; private set; }

    /// <summary>Kaynak belge: satın alma, bakım, sefer.</summary>
    public Guid? SourceId { get; private set; }
    public string? SourceType { get; private set; }
    public string? Reference { get; private set; }
    public string? Notes { get; private set; }

    private StockMovement() { }

    public static StockMovement Create(
        Guid stockItemId, Guid warehouseId, StockMovementType type, StockEffect effect,
        long unitCost, DateOnly movementDate, Guid? sourceId = null, string? sourceType = null,
        string? reference = null, string? notes = null) =>
        new()
        {
            StockItemId = stockItemId,
            WarehouseId = warehouseId,
            Type = type,
            Quantity = effect.QuantityChange,
            UnitCost = unitCost,
            Value = effect.ValueChange,
            BalanceAfter = effect.After.Quantity,
            MovementDate = movementDate,
            SourceId = sourceId,
            SourceType = sourceType?.Trim().ToLowerInvariant(),
            Reference = reference?.Trim(),
            Notes = notes?.Trim(),
        };

    public bool IsInbound => Quantity > 0;
}
