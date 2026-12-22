using System.Globalization;

namespace Rota.ClientApp.Components.LoadPlan;

/// <summary>
/// Siluet ailesi. Kasa tipi listesi büyüyebilir ama çizim dört şablona indirgenir: kaç tip
/// eklenirse eklensin yeni bir çizim yazmak gerekmesin diye eşleme <see cref="ShapeFor"/>
/// içinde tek yerde tutulur.
/// </summary>
public enum CargoBodyShape
{
    /// <summary>Panelvan — tek parça gövde, iki aks.</summary>
    Van,

    /// <summary>Kamyon — kabin ve kasa aynı şasi üzerinde.</summary>
    RigidTruck,

    /// <summary>Çekici + dorse — ön yük noktası kingpin.</summary>
    SemiTrailer,

    /// <summary>Çekici + konteyner şasi — üzerinde ayrık konteyner.</summary>
    ContainerChassis,
}

public static class CargoBodyArt
{
    /// <summary>
    /// Gövde tipinin siluet ailesi. Tip bilinmiyorsa (eski planlar gövde tipini saklamıyordu,
    /// ya da araç "Custom" ölçüyle tanımlanmış) tır varsayılır — filodaki en yaygın araç odur
    /// ve kingpin/aks etiketleri de o kabulle doğru okunur.
    /// </summary>
    public static CargoBodyShape ShapeFor(string? bodyType) => bodyType switch
    {
        "Van" => CargoBodyShape.Van,
        "Truck7_5t" or "Truck12t" => CargoBodyShape.RigidTruck,
        "Container20ft" or "Container40ft" or "Container40ftHighCube" or "Container45ftHighCube"
            => CargoBodyShape.ContainerChassis,
        _ => CargoBodyShape.SemiTrailer,
    };

    /// <summary>
    /// Ön yük noktasının adı. Yarı römorkta yükün ön payı akstan değil, dorseyi çekiciye
    /// bağlayan kingpinden geçer; tek parça araçta doğrudan ön akstır.
    /// </summary>
    public static string FrontPointLabel(CargoBodyShape shape) =>
        shape is CargoBodyShape.SemiTrailer or CargoBodyShape.ContainerChassis ? "Kingpin" : "Ön Aks";

    /// <summary>Siluetin çizildiği sabit kullanıcı-birim alanı; çağıran SVG bunu ölçekler.</summary>
    public const double ViewWidth = 340, ViewHeight = 112;

    /// <summary>
    /// Siluet üzerindeki ilgi noktaları (çizim birimi). Ağırlık dağılımı işaretçileri buradan
    /// konumlanır; çizim değişirse tek yerde güncellenir ve etiketler yerinden oynamaz.
    /// </summary>
    /// <param name="FrontX">Ön yük noktası — kingpin ya da ön aks.</param>
    /// <param name="RearX">Arka aks grubunun ortası.</param>
    /// <param name="GroundY">Zemin çizgisi.</param>
    /// <param name="BayLeftX">Yük alanının ön ucu — yük konumu göstergesi buradan başlar.</param>
    /// <param name="BayRightX">Yük alanının arka ucu.</param>
    /// <param name="BayTopY">Kasa tavanı — konum göstergesi bunun üstüne çizilir.</param>
    public sealed record BodyAnchors(
        double FrontX, double RearX, double GroundY,
        double BayLeftX, double BayRightX, double BayTopY);

    /// <summary>Kasa biçimine göre çizimin bağlantı noktalarını verir.</summary>
    /// <param name="compact">
    /// Kısa gövde — 20' konteyner. Siluetler karikatür değil oran taşır: 20'lik bir konteyneri
    /// 40'lık ile aynı boyda çizmek, ekranda iki farklı aracı aynı gösterir.
    /// </param>
    public static BodyAnchors AnchorsFor(CargoBodyShape shape, bool compact = false) => shape switch
    {
        CargoBodyShape.Van => new(104, 232, 104, 130, 262, 34),
        CargoBodyShape.RigidTruck => new(66, 252, 104, 102, 294, 28),
        CargoBodyShape.ContainerChassis when compact => new(68, 211, 104, 120, 244, 28),
        CargoBodyShape.ContainerChassis => new(68, 294, 104, 80, 322, 28),
        _ => new(68, 298, 104, 72, 330, 26),
    };

    /// <summary>20' konteyner kısa şasiyle çizilir; diğer kasalar tam boy.</summary>
    public static bool IsCompact(string? bodyType) => bodyType is "Container20ft";

    /// <summary>Kasa hacmi (m³) — iç ölçülerden.</summary>
    public static double VolumeM3(int lengthMm, int widthMm, int heightMm) =>
        (double)lengthMm * widthMm * heightMm / 1_000_000_000d;

    /// <summary>Kilogramı tona çevirir; tablo ve etiketlerde ton okunaklı olan birim.</summary>
    public static string Tonnes(double kg, int decimals = 1) =>
        (kg / 1_000d).ToString("N" + decimals, CultureInfo.GetCultureInfo("tr-TR"));
}

/// <summary>
/// Eksen-hizalı bir kutunun izometrik izdüşümü. Ölçekleme <b>oransaldır</b>: 13,6 m dorse
/// gerçekten uzun, panelvan gerçekten kısa görünür — teknik çizimin işi ölçüyü doğru
/// hissettirmek. Kutu, verilen çerçeveye sığacak en büyük ölçekle yerleştirilir.
/// </summary>
public sealed class IsoView
{
    // Eksen yönleri (ekran birimi, y aşağı pozitif): uzunluk sağa doğru hafif aşağı, derinlik
    // sola yukarı, yükseklik yukarı. Böylece görünen yüzeyler ön uzun yüz, üst yüz ve sağ
    // kapak olur; ölçü çizgileri için alt, sağ ve üst-sol boşlukta yer kalır.
    //
    // Uzunluk eksenindeki eğim bilinçli olarak küçük: 13,6 m'lik bir dorsede dik bir açı,
    // kutuyu sağa doğru devriliyormuş gibi gösteriyor.
    private const double ExX = 1.00, ExY = 0.09;
    private const double EyX = -0.56, EyY = -0.36;
    private const double EzY = -1.00;

    private readonly double _scale, _offsetX, _offsetY;

    public IsoView(
        int lengthMm, int widthMm, int heightMm,
        double frameX, double frameY, double frameWidth, double frameHeight)
    {
        double l = Math.Max(1, lengthMm), w = Math.Max(1, widthMm), h = Math.Max(1, heightMm);

        // Sekiz köşenin birim ölçekli izdüşümünden sınır kutusu: ölçek buradan çıkar.
        double minX = 0, maxX = 0, minY = 0, maxY = 0;
        foreach (var (x, y, z) in Corners(l, w, h))
        {
            var px = x * ExX + y * EyX;
            var py = x * ExY + y * EyY + z * EzY;

            minX = Math.Min(minX, px); maxX = Math.Max(maxX, px);
            minY = Math.Min(minY, py); maxY = Math.Max(maxY, py);
        }

        var spanX = Math.Max(1e-6, maxX - minX);
        var spanY = Math.Max(1e-6, maxY - minY);

        _scale = Math.Min(frameWidth / spanX, frameHeight / spanY);

        // Çerçeve içinde ortalanır.
        _offsetX = frameX + (frameWidth - spanX * _scale) / 2 - minX * _scale;
        _offsetY = frameY + (frameHeight - spanY * _scale) / 2 - minY * _scale;
    }

    private static IEnumerable<(double X, double Y, double Z)> Corners(double l, double w, double h)
    {
        yield return (0, 0, 0); yield return (l, 0, 0); yield return (l, w, 0); yield return (0, w, 0);
        yield return (0, 0, h); yield return (l, 0, h); yield return (l, w, h); yield return (0, w, h);
    }

    /// <summary>Kasa içi (x uzunluk, y derinlik, z yükseklik — mm) noktasının ekran karşılığı.</summary>
    public (double X, double Y) P(double x, double y, double z) =>
        (_offsetX + (x * ExX + y * EyX) * _scale,
         _offsetY + (x * ExY + y * EyY + z * EzY) * _scale);

    /// <summary><c>points</c> özniteliği için köşe listesi.</summary>
    public string Polygon(params (double X, double Y, double Z)[] points) =>
        string.Join(' ', points.Select(p =>
        {
            var (x, y) = P(p.X, p.Y, p.Z);
            return Fmt(x) + "," + Fmt(y);
        }));

    /// <summary>SVG sayısı — kültürden bağımsız nokta ayraçlı, iki hane yeterli.</summary>
    public static string Fmt(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
