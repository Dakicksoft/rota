namespace Rota.StoreApp.Services;

/// <summary>Vitrinin dağıtım ayarları.</summary>
public sealed class StoreOptions
{
    public string ApiBaseUrl { get; set; } = "";

    /// <summary>
    /// Hangi mağazanın vitrini olduğunu belirleyen anahtar (<c>store_...</c>).
    ///
    /// <para>Gizli bir sır değil: vitrin sayfasıyla birlikte her ziyaretçinin tarayıcısına
    /// iniyor ve yalnızca mağazayı seçiyor. Sepet ve ödeme yetkisi buradan gelmiyor.</para>
    /// </summary>
    public string StoreKey { get; set; } = "";

    /// <summary>Çözümleme sonrası doldurulan mağaza bilgisi; başlıkta gösteriliyor.</summary>
    public string StoreName { get; set; } = "";

    public string Currency { get; set; } = "TRY";

    /// <summary>Mağaza kapalıysa vitrin "şu an kapalıyız" diyor, ürün göstermiyor.</summary>
    public bool Online { get; set; } = true;

    /// <summary>
    /// Adresteki mağaza yolu (<c>store.rota.solutions/<b>magaza-adi</b></c>).
    ///
    /// <para>Yol tabanlı dağıtımda dolu, tek mağazalı dağıtımda boş. Boşken bütün adresler
    /// eskisi gibi kökten üretiliyor, yani mevcut kurulum değişmeden çalışıyor.</para>
    /// </summary>
    public string? PathSlug { get; set; }

    /// <summary>
    /// Uygulama içi adres üretir ve gerekiyorsa başına mağaza yolunu koyar.
    ///
    /// <para>Bu olmadan <c>/cart</c> gibi kök-göreli bir bağlantı mağaza yolunu düşürüyor:
    /// istemci tarafında gezerken fark edilmiyor çünkü mağaza bellekte çözülmüş durumda,
    /// ama kullanıcı o adreste sayfayı yenilediğinde ya da bağlantıyı paylaştığında
    /// vitrin hangi mağaza olduğunu bilemiyor.</para>
    /// </summary>
    public string Url(string path = "")
    {
        var clean = path.Trim('/');

        if (string.IsNullOrWhiteSpace(PathSlug))
            return "/" + clean;

        return string.IsNullOrEmpty(clean) ? $"/{PathSlug}" : $"/{PathSlug}/{clean}";
    }
}
