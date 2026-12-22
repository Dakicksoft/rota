using MudBlazor;
using MudBlazor.Utilities;
using Rota.UiKit;

namespace Rota.Tests.ClientApp;

/// <summary>
/// Tema renklerinin okunabilirlik denetimi (WCAG 2.1 kontrast oranı).
///
/// <para>Bu test göz kararını değil hesabı bekçi yapıyor. Renk paletine elle dokunmak
/// kolay ve sonucu ancak o rengin çıktığı ekranı gece modunda açınca fark ediliyor —
/// nitekim burada kilitlenen yedi değer tam olarak öyle kaçmıştı: koyu temada anlam
/// renkleri okunabilsin diye açılmış, ama dolgu olarak kullanıldıklarında üstlerindeki
/// beyaz yazı 1.60:1'e kadar düşmüştü.</para>
///
/// <para>Eşikler WCAG AA: normal metin için 4.5:1, ikon ve çizgi gibi metin dışı
/// öğeler için 3:1. Devre dışı bileşenler standart gereği muaf, o yüzden burada yok.</para>
/// </summary>
[TestFixture]
public sealed class ThemeContrastTests
{
    private const double NormalText = 4.5;
    private const double NonText = 3.0;

    private static MudTheme Theme => global::Rota.UiKit.Theme.ApplicationTheme();

    /// <summary>WCAG 2.1 bağıl parlaklık (relative luminance).</summary>
    private static double Luminance(MudColor c)
    {
        static double Channel(byte v)
        {
            var s = v / 255d;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    private static double Contrast(MudColor a, MudColor b)
    {
        double la = Luminance(a), lb = Luminance(b);
        var (hi, lo) = la > lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static void AssertContrast(string what, MudColor fg, MudColor bg, double min)
    {
        var ratio = Contrast(fg, bg);

        Assert.That(ratio, Is.GreaterThanOrEqualTo(min),
            $"{what}: {ratio:0.00}:1 — en az {min:0.0}:1 olmalı ({fg.ToString(MudColorOutputFormats.Hex)} / {bg.ToString(MudColorOutputFormats.Hex)})");
    }

    [Test]
    public void Gunduz_temasinda_metin_okunuyor()
    {
        var p = Theme.PaletteLight;

        Assert.Multiple(() =>
        {
            AssertContrast("Ana metin / yüzey", p.TextPrimary, p.Surface, NormalText);
            AssertContrast("İkincil metin / yüzey", p.TextSecondary, p.Surface, NormalText);
            AssertContrast("İkincil metin / zemin", p.TextSecondary, p.Background, NormalText);
            AssertContrast("Üst bar yazısı", p.AppbarText, p.AppbarBackground, NormalText);
        });
    }

    [Test]
    public void Gece_temasinda_metin_okunuyor()
    {
        var p = Theme.PaletteDark;

        Assert.Multiple(() =>
        {
            AssertContrast("Ana metin / yüzey", p.TextPrimary, p.Surface, NormalText);
            AssertContrast("İkincil metin / yüzey", p.TextSecondary, p.Surface, NormalText);
            AssertContrast("İkincil metin / zemin", p.TextSecondary, p.Background, NormalText);
            AssertContrast("Üst bar yazısı", p.AppbarText, p.AppbarBackground, NormalText);
            AssertContrast("Çekmece yazısı", p.DrawerText, p.DrawerBackground, NormalText);
        });
    }

    /// <summary>
    /// Dolgulu rozetler. Sipariş durumu rozetleri MudChip'in varsayılan dolgulu
    /// türünde çiziliyor: zemin anlam rengi, yazı ise ContrastText. Kaçan yedi
    /// değerin altısı buradaydı.
    /// </summary>
    [Test]
    public void Gunduz_temasinda_dolgulu_rozetler_okunuyor()
    {
        var p = Theme.PaletteLight;

        Assert.Multiple(() =>
        {
            AssertContrast("Birincil dolgu", p.PrimaryContrastText, p.Primary, NormalText);
            AssertContrast("İkincil dolgu", p.SecondaryContrastText, p.Secondary, NormalText);
            AssertContrast("Üçüncül dolgu", p.TertiaryContrastText, p.Tertiary, NormalText);
            AssertContrast("Başarı dolgu", p.SuccessContrastText, p.Success, NormalText);
            AssertContrast("Bilgi dolgu", p.InfoContrastText, p.Info, NormalText);
            AssertContrast("Uyarı dolgu", p.WarningContrastText, p.Warning, NormalText);
            AssertContrast("Hata dolgu", p.ErrorContrastText, p.Error, NormalText);
        });
    }

    [Test]
    public void Gece_temasinda_dolgulu_rozetler_okunuyor()
    {
        var p = Theme.PaletteDark;

        Assert.Multiple(() =>
        {
            AssertContrast("Birincil dolgu", p.PrimaryContrastText, p.Primary, NormalText);
            AssertContrast("İkincil dolgu", p.SecondaryContrastText, p.Secondary, NormalText);
            AssertContrast("Üçüncül dolgu", p.TertiaryContrastText, p.Tertiary, NormalText);
            AssertContrast("Başarı dolgu", p.SuccessContrastText, p.Success, NormalText);
            AssertContrast("Bilgi dolgu", p.InfoContrastText, p.Info, NormalText);
            AssertContrast("Uyarı dolgu", p.WarningContrastText, p.Warning, NormalText);
            AssertContrast("Hata dolgu", p.ErrorContrastText, p.Error, NormalText);
        });
    }

    /// <summary>
    /// Anlam renkleri ikon ve çizgi olarak da kullanılıyor (durum ikonu, ilerleme
    /// çubuğu, uyarı kenarı). Metin dışı öğe eşiği 3:1.
    /// </summary>
    [Test]
    public void Anlam_renkleri_ikon_olarak_da_seciliyor()
    {
        var light = Theme.PaletteLight;
        var dark = Theme.PaletteDark;

        Assert.Multiple(() =>
        {
            AssertContrast("Gündüz başarı ikonu", light.Success, light.Surface, NonText);
            AssertContrast("Gündüz bilgi ikonu", light.Info, light.Surface, NonText);
            AssertContrast("Gündüz uyarı ikonu", light.Warning, light.Surface, NonText);
            AssertContrast("Gündüz hata ikonu", light.Error, light.Surface, NonText);

            AssertContrast("Gece başarı ikonu", dark.Success, dark.Surface, NonText);
            AssertContrast("Gece bilgi ikonu", dark.Info, dark.Surface, NonText);
            AssertContrast("Gece uyarı ikonu", dark.Warning, dark.Surface, NonText);
            AssertContrast("Gece hata ikonu", dark.Error, dark.Surface, NonText);
        });
    }

    /// <summary>
    /// Odak halkası temanın birincil rengini kullanıyor; klavyeyle gezen kişinin
    /// nerede olduğunu görebilmesi buna bağlı. Metin dışı öğe eşiği geçerli.
    /// </summary>
    [Test]
    public void Odak_halkasi_iki_temada_da_goruluyor()
    {
        var light = Theme.PaletteLight;
        var dark = Theme.PaletteDark;

        Assert.Multiple(() =>
        {
            AssertContrast("Gündüz halka / yüzey", light.Primary, light.Surface, NonText);
            AssertContrast("Gündüz halka / zemin", light.Primary, light.Background, NonText);
            AssertContrast("Gece halka / yüzey", dark.Primary, dark.Surface, NonText);
            AssertContrast("Gece halka / zemin", dark.Primary, dark.Background, NonText);
        });
    }
}
