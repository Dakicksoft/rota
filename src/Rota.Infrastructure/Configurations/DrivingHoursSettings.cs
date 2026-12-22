namespace Rota.Infrastructure.Configurations;

/// <summary>
/// Çalışma-dinlenme (AETR) değerlendirmesi. <c>appsettings</c> <c>DrivingHours</c> bölümü.
/// </summary>
public sealed class DrivingHoursSettings
{
    public const string Key = "DrivingHours";

    /// <summary>
    /// Haftalık ve iki haftalık kotanın başladığı saat dilimi — UTC'ye göre saat farkı.
    ///
    /// <para><b>Varsayılan sıfır, yani UTC.</b> Dijital takograf zamanı UTC yazar ve
    /// denetimde de UTC okunur; takograf kaynaklı veride doğru olan budur. Türkiye'de
    /// hafta bu ayarla pazartesi 03:00'te (yerel) başlar.</para>
    ///
    /// <para><c>3</c> verildiğinde hafta yerel saatle pazartesi 00:00'da başlar.
    /// Kayıtlarını takograftan değil sürücü beyanından üreten filo için bu daha
    /// anlaşılırdır: operasyonun "bu hafta" dediği ile ekranın saydığı aynı olur.
    /// Yarım saatlik dilimler için ondalık yazılabilir (örneğin İran: <c>3.5</c>).</para>
    ///
    /// <para>Ayar değiştiğinde hafta sınırı kayar; kotanın dolmasına az kalan sürücülerde
    /// sayılar bir defaya mahsus sıçrar. Hafta ortasında değiştirilmemeli.</para>
    /// </summary>
    public double WeekStartOffsetHours { get; set; }
}
