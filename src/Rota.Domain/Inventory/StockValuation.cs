namespace Rota.Domain.Inventory;

/// <summary>Stok hareketinin yönü ve sebebi.</summary>
public enum StockMovementType
{
    /// <summary>Satın alma girişi.</summary>
    Purchase = 0,

    /// <summary>Depodan çıkış — sarf, sefere verilen malzeme.</summary>
    Issue = 1,

    /// <summary>Depolar arası transfer — çıkış tarafı.</summary>
    TransferOut = 2,

    /// <summary>Depolar arası transfer — giriş tarafı.</summary>
    TransferIn = 3,

    /// <summary>Sayım fazlası.</summary>
    CountSurplus = 4,

    /// <summary>Sayım eksiği, fire, hasar.</summary>
    CountShortage = 5,

    /// <summary>Tedarikçiye iade.</summary>
    ReturnToVendor = 6,

    /// <summary>Açılış bakiyesi.</summary>
    Opening = 7,

    /// <summary>
    /// Mal kabul iptali. Ayrı tip: ne sarf ne fire — girmemesi gereken malın çıkışı.
    /// Sayım ve fire raporlarına karışırsa depo performansı yanlış görünür.
    /// </summary>
    ReceiptReversal = 8,
}

/// <summary>Stoğun o andaki durumu.</summary>
/// <param name="Quantity">Miktar (binde — 1.500 = 1,5 adet/kg).</param>
/// <param name="TotalValue">Toplam değer (kuruş).</param>
public sealed record StockPosition(long Quantity, long TotalValue)
{
    /// <summary>Ağırlıklı ortalama birim maliyet (kuruş); stok yoksa sıfır.</summary>
    public long UnitCost => Quantity == 0
        ? 0
        : (long)Math.Round(TotalValue / (decimal)Quantity * StockValuation.QuantityScale,
            MidpointRounding.AwayFromZero);

    public static StockPosition Empty { get; } = new(0, 0);
}

/// <summary>Bir hareketin stok üzerindeki etkisi.</summary>
/// <param name="ValueChange">Stok değerindeki değişim (kuruş); çıkışta eksi.</param>
public sealed record StockEffect(
    StockPosition Before, StockPosition After, long QuantityChange, long ValueChange)
{
    /// <summary>Çıkışın maliyeti — giderleşecek tutar (kuruş).</summary>
    public long CostOfIssue => ValueChange < 0 ? -ValueChange : 0;
}

/// <summary>
/// Stok değerleme — saf, yan-etkisiz.
///
/// <para><b>Yöntem ağırlıklı ortalama maliyet.</b> Aynı malzeme farklı tarihlerde farklı
/// fiyata alınır; çıkışta hangi partinin gittiğini bilmek çoğu depo için mümkün değildir.
/// Ortalama maliyet, girişte yeniden hesaplanır ve çıkışta <b>o anki</b> ortalamadan
/// düşülür. Çıkışta ortalamayı yeniden hesaplamak yaygın bir hatadır: çıkış birim
/// maliyeti değiştirmez, yalnızca miktarı ve toplam değeri orantılı azaltır.</para>
///
/// <para>Miktar <b>binde</b> tutulur (1.500 = 1,5). Kesirli miktar ondalık sayıyla
/// tutulursa toplama sırasında yuvarlama hatası birikir; tam sayı bu sorunu ortadan
/// kaldırır.</para>
/// </summary>
public static class StockValuation
{
    /// <summary>Miktarın ölçeği — bir birim 1.000 olarak tutulur.</summary>
    public const int QuantityScale = 1_000;

    /// <summary>
    /// Girişi uygular: miktar ve değer artar, birim maliyet yeniden hesaplanır.
    /// </summary>
    /// <param name="quantity">Giren miktar (binde).</param>
    /// <param name="unitCost">Giriş birim maliyeti (kuruş).</param>
    public static StockEffect Receive(StockPosition current, long quantity, long unitCost)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        ArgumentOutOfRangeException.ThrowIfNegative(unitCost);

        var value = (long)Math.Round(
            quantity / (decimal)QuantityScale * unitCost, MidpointRounding.AwayFromZero);

        var after = new StockPosition(current.Quantity + quantity, current.TotalValue + value);
        return new StockEffect(current, after, quantity, value);
    }

    /// <summary>
    /// Çıkışı uygular: miktar ve değer o anki ortalama maliyetten düşer. Birim maliyet
    /// değişmez.
    /// </summary>
    public static StockEffect Issue(StockPosition current, long quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        if (quantity > current.Quantity)
            throw new InvalidOperationException(
                $"Stokta {Format(current.Quantity)} var; {Format(quantity)} çıkış yapılamaz.");

        // Son birim çıkarken kalan değeri de sıfırlamak gerekir: oransal hesap kuruş
        // artığı bırakabilir ve stok sıfırken değer sıfırdan farklı görünürdü.
        var value = quantity == current.Quantity
            ? current.TotalValue
            : (long)Math.Round(
                current.TotalValue * (quantity / (decimal)current.Quantity),
                MidpointRounding.AwayFromZero);

        var after = new StockPosition(current.Quantity - quantity, current.TotalValue - value);
        return new StockEffect(current, after, -quantity, -value);
    }

    /// <summary>
    /// Sayım sonucunu uygular: fark artıysa o anki birim maliyetle giriş, eksiyse çıkış.
    /// </summary>
    /// <param name="countedQuantity">Sayımda bulunan miktar (binde).</param>
    public static StockEffect Count(StockPosition current, long countedQuantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(countedQuantity);

        var difference = countedQuantity - current.Quantity;

        if (difference == 0) return new StockEffect(current, current, 0, 0);

        // Fazlalık, mevcut ortalama maliyetle değerlenir — başka bir fiyat bilgisi yoktur.
        return difference > 0
            ? Receive(current, difference, current.UnitCost)
            : Issue(current, -difference);
    }

    /// <summary>Miktarı okunur biçime çevirir (1.500 → "1,5").</summary>
    public static string Format(long quantity) =>
        (quantity / (decimal)QuantityScale).ToString("0.###");

    /// <summary>Ondalık miktarı binde ölçeğine çevirir.</summary>
    public static long ToScale(decimal quantity) =>
        (long)Math.Round(quantity * QuantityScale, MidpointRounding.AwayFromZero);

    /// <summary>Hareketin stoğu artırıp artırmadığı.</summary>
    public static bool IsInbound(StockMovementType type) => type switch
    {
        StockMovementType.Purchase => true,
        StockMovementType.TransferIn => true,
        StockMovementType.CountSurplus => true,
        StockMovementType.Opening => true,
        _ => false,
    };

    public static string Label(StockMovementType type) => type switch
    {
        StockMovementType.Purchase => "Satın alma girişi",
        StockMovementType.Issue => "Depodan çıkış",
        StockMovementType.TransferOut => "Transfer çıkışı",
        StockMovementType.TransferIn => "Transfer girişi",
        StockMovementType.CountSurplus => "Sayım fazlası",
        StockMovementType.CountShortage => "Sayım eksiği",
        StockMovementType.ReturnToVendor => "Tedarikçiye iade",
        StockMovementType.Opening => "Açılış",
        _ => type.ToString(),
    };
}
