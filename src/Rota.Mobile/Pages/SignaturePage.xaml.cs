using Rota.Mobile.Controls;

namespace Rota.Mobile.Pages;

/// <summary>
/// İmzayı tam ekranda alıp PNG olarak çağırana verir.
///
/// <para><b>Neden ayrı bir ekran:</b> imza alanı teslim kanıtı sayfasının ScrollView'ı
/// içindeydi ve orada imza atılamıyordu — parmağın aşağı hareketini kaydırma alıyor, çizgi
/// yarıda kesiliyordu. Alanı kaydırmanın dışına çıkarmak tek gerçek çözüm; kanıt sayfasının
/// kendisi kaydırılabilir kalmak zorunda çünkü altında fotoğraf ve açıklama da var.</para>
///
/// <para><b>Neden sonucu beklemek yerine geri çağırım:</b> kalıcı ekranı bekleyip
/// "kapandığında ne döndü" diye sormak, ekranın kapanışını hayat döngüsü olaylarına bağlamak
/// demek. Android'de uygulama arka plana alındığında da <c>OnDisappearing</c> geliyor ve
/// bekleyen taraf, imza hâlâ ekranda dururken "vazgeçildi" cevabını alırdı. Kaydet'e
/// basıldığında imzayı doğrudan vermek, bu soruyu tamamen ortadan kaldırıyor.</para>
///
/// <para>Bağımlılığı yok ve DI'a kayıtlı değil: <see cref="ProofPage"/> bunu doğrudan kuruyor
/// — <see cref="LocationConsentPage"/> gibi tek kullanımlık bir ekran.</para>
/// </summary>
public partial class SignaturePage : ContentPage
{
    private readonly Action<byte[]> _saved;
    private bool _closing;

    /// <summary>İmza ekranını, imza kaydedilince çağrılacak işlemle açar.</summary>
    /// <param name="saved">
    /// Kaydedilen imzanın PNG'si. Vazgeçildiğinde ya da ekran başka bir yolla kapandığında
    /// hiç çağrılmıyor: imza yoksa haber de yok.
    /// </param>
    public SignaturePage(Action<byte[]> saved)
    {
        InitializeComponent();
        _saved = saved;

        // Yalnızca alt panel daraltılıyor; imza alanı geniş ekranda tam genişlikte kalıyor.
        this.Constrain(Panel, ContentColumn.Width);

        // Kaydet ilk çizgiyle açılıyor. Boş bir alanı kaydetmek, kanıt diye bembeyaz bir
        // dosya yüklemek olurdu — tek dokunuş imza sayılmıyor (bkz. SignaturePad).
        Signature.EndInteraction += (_, _) => SaveButton.IsEnabled = Signature.HasSignature;
    }

    private void OnClearClicked(object? sender, EventArgs e)
    {
        Signature.Clear();
        SaveButton.IsEnabled = false;
    }

    private async void OnSaveClicked(object? sender, EventArgs e)
    {
        if (_closing || !Signature.HasSignature) return;

        var png = await CaptureAsync();

        // Görüntü alınamadıysa ekran kapanmıyor: kapansaydı imza da kaybolurdu ve sürücü
        // müşteriden ikinci kez imza istemek zorunda kalırdı.
        if (png is null)
        {
            await DisplayAlert("İmza", "İmza kaydedilemedi. Tekrar deneyin.", "Tamam");
            return;
        }

        // Önce haber, sonra kapanış: kanıt sayfası imzayı, kendisi görünür olmadan önce
        // yerleştiriyor. Tersi sıra, açılan sayfada önizlemenin sonradan "belirmesi" olurdu.
        _closing = true;
        _saved(png);

        await Navigation.PopModalAsync();
    }

    private async void OnCancelClicked(object? sender, EventArgs e)
    {
        // İki kere dokunma: ilk dokunuş sayfayı zaten kapattıysa ikincisi görmezden geliniyor.
        if (_closing) return;

        _closing = true;
        await Navigation.PopModalAsync();
    }

    /// <summary>İmza alanının görüntüsünü PNG olarak alır.</summary>
    private async Task<byte[]?> CaptureAsync()
    {
        try
        {
            // Yalnızca imza alanı: kılavuz çizgi ve düğmeler görüntünün dışında kalıyor.
            var screenshot = await Signature.CaptureAsync();
            if (screenshot is null) return null;

            await using var stream = await screenshot.OpenReadAsync();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);

            return buffer.ToArray();
        }
        catch (Exception e) when (e is FeatureNotSupportedException or NotSupportedException
                                      or InvalidOperationException)
        {
            return null;
        }
    }
}
