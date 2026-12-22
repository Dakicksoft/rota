using Rota.Mobile.Controls;

namespace Rota.Mobile.Pages;

/// <summary>
/// Konum açıklaması. Kalıcı (modal) açılıyor ve cevabı <see cref="Answer"/> ile döndürüyor;
/// çağıran taraf bu cevabı bekleyip ancak "izin ver" geldiyse sistem iznini istiyor.
///
/// <para>Kalıcı olması bilinçli: sürücü bu ekranı görev listesinin üstünde görüyor ve cevap
/// vermeden geçemiyor. Bir sekme ya da ayar satırı olsaydı, izin istemeden önce gösterilmiş
/// sayılmazdı — Play'in istediği tam olarak sıranın bu olması.</para>
///
/// <para><b>iOS'ta cevap her zaman <c>true</c>.</b> Orada tek düğme var ("Devam") ve ardından
/// sistem istemi geliyor; ret uygulamada değil, sistem isteminde veriliyor (bkz. XAML'deki
/// "Karar" bölümü, App Store 5.1.1(iv)). <see cref="OnRefuseClicked"/> yalnızca Android'de
/// erişilebilir durumda.</para>
///
/// <para>Bağımlılığı yok ve DI'a kayıtlı değil: <see cref="Services.LocationConsent"/> bunu
/// doğrudan kuruyor. Kaydetmek, tek kullanımlık bir ekranı uygulama ömrü boyunca yaşayan bir
/// kaba koymak olurdu.</para>
/// </summary>
public partial class LocationConsentPage : ContentPage
{
    private readonly TaskCompletionSource<bool> _answer = new();

    public LocationConsentPage()
    {
        InitializeComponent();

        this.Constrain(Root, ContentColumn.Width);
    }

    /// <summary>Sürücünün cevabı: izin verildi mi.</summary>
    public Task<bool> Answer => _answer.Task;

    private async void OnAcceptClicked(object? sender, EventArgs e) => await CloseAsync(true);

    private async void OnRefuseClicked(object? sender, EventArgs e) => await CloseAsync(false);

    /// <summary>
    /// Donanım geri tuşu yutuluyor.
    ///
    /// <para>Cevapsız kapanan bir onay ekranı üçüncü bir hâl bırakırdı: "soruldu ve reddedildi" ile
    /// "hiç sorulmadı" arasında. O hâlde uygulama bir sonraki açılışta aynı ekranı yeniden gösterir
    /// ve sürücü, cevap vermediği için bezdirilmiş olurdu.</para>
    /// </summary>
    protected override bool OnBackButtonPressed() => true;

    private async Task CloseAsync(bool accepted)
    {
        // İki kere dokunma: ilk dokunuş sayfayı zaten kapattıysa ikincisi görmezden geliniyor,
        // yoksa TaskCompletionSource ikinci SetResult ile patlıyor.
        if (_answer.Task.IsCompleted) return;

        await Navigation.PopModalAsync();
        _answer.TrySetResult(accepted);
    }
}
