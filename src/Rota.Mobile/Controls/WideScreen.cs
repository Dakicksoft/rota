namespace Rota.Mobile.Controls;

/// <summary>
/// İçerik sütununun genişlikleri. Tek yerde duruyorlar: sayfa sayfa farklı sayılar, iPad'de
/// ekrandan ekrana kayan bir kenar çizgisi demek olurdu.
/// </summary>
public static class ContentColumn
{
    /// <summary>Liste, detay ve kanıt ekranları.</summary>
    public const double Width = 640;

    /// <summary>Form ekranları — iki alan ve bir düğme, "kutu" gibi dursun diye daha dar.</summary>
    public const double Form = 420;
}

/// <summary>
/// Geniş ekranda içerik sütununu sınırlar ve ortalar.
///
/// <para><b>Neden gerekli:</b> uygulamanın düzenleri telefon için kuruldu ve iPad'de olduğu gibi
/// esniyor — 13 inçlik bir ekranda giriş formunun düğmesi 1400 piksel genişliğinde bir amber şeride
/// dönüşüyor. Bu yalnızca çirkin değil; App Review'ın <b>Guideline 4.0 — Design</b> ile geri
/// çevirdiği şeyin tarifi: iPad'e uyarlanmamış, yalnızca gerilmiş bir telefon uygulaması.</para>
///
/// <para><b>Neden XAML'de <c>MaximumWidthRequest</c> değil:</b> tek başına sola yaslıyor, ortalamak
/// için <c>HorizontalOptions="Center"</c> gerekiyor, o da öğeyi içeriğine göre boyutlandırıyor — ve
/// telefonda form, düğme yazısı kadar daralıyor. İkisi birlikte çalışmıyor.</para>
///
/// <para><b>Neden <c>WidthRequest</c> da değil:</b> denendi ve düzen doğru daraldı, ama genişlik
/// isteği ölçüm sırasında alt öğelere geçmedi — sarması gereken bir alt bilgi satırı kendi doğal
/// genişliğinde ölçülüp tek satır hâlinde kırpıldı. Dolgu ise her zaman geçiyor: bir kabın iç
/// boşluğu, çocuklarına verilen genişliğin tanımı.</para>
///
/// <para><b>Neden <c>OnIdiom</c> ile sabit genişlik değil:</b> iPad çoklu görevde (Split View,
/// Slide Over) uygulama penceresi 320 piksele kadar iniyor ama idiom hâlâ Tablet. Sabit bir 560,
/// o pencerede taşardı. Ölçü pencereden okunuyor, cihaz türünden değil.</para>
/// </summary>
public static class WideScreen
{
    /// <summary>
    /// <paramref name="container"/> içeriğini <paramref name="max"/> genişliğinde bir sütuna
    /// sıkıştırıp ortalar; sayfa dar olduğunda kabın kendi dolgusu olduğu gibi kalıyor.
    /// </summary>
    public static void Constrain(this ContentPage page, Layout container, double max)
    {
        // Kabın kendi dolgusu bir kez okunuyor. Her ölçümde okunsaydı, uygulanan iç boşluk bir
        // sonraki ölçümün tabanı olur ve pencere her yeniden boyutlandığında içerik daha da
        // daralırdı.
        var original = container.Padding;

        void Apply()
        {
            // Ölçülmemiş sayfa -1 döndürüyor. O anda karar vermek, telefonu tablet sanmak olurdu.
            if (page.Width <= 0) return;

            var inset = Math.Max(0, (page.Width - max) / 2);

            container.Padding = new Thickness(
                original.Left + inset, original.Top,
                original.Right + inset, original.Bottom);
        }

        page.SizeChanged += (_, _) => Apply();
        Apply();
    }
}
