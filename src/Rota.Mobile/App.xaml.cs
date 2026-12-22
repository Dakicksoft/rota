using Rota.Mobile.Services;

namespace Rota.Mobile;

public partial class App : Application
{
    private readonly LocationReporter _location;
    private readonly DriverSession _session;

    public App(LocationReporter location, DriverSession session)
    {
        InitializeComponent();
        _location = location;
        _session = session;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new AppShell()) { Title = "Rota Sürücü" };

        // Arka plana geçmek Android'de takibi DURDURMUYOR. Vardiyanın anlamı bu: sürücü
        // telefonu cebine koyduğunda da haritada görünmeli. Süreci ayakta tutan kanca
        // BackgroundLocation'da ve kalıcı bildirim takibin sürdüğünü sürücüye söylüyor.
        //
        // Bu yüzden burada Stopped'a bağlı bir durdurma yok. Eskiden vardı ve arka plan
        // izni alınmadığı için doğruydu; şimdi olsaydı, eklenen bütün altyapıyı her
        // ekran kapanışında iptal ederdi.
        //
        // iOS'ta durdurmayı sistem yapıyor: arka plan konumu Guideline 2.5.4 nedeniyle
        // kaldırıldı, uygulama askıya alındığında döngü de duruyor. Aşağıdaki Resumed
        // kancası orada yalnızca yeniden başlatma değil, takibin tek başlama yolu.
        //
        // Yalnızca oturum açıkken: giriş ekranındaki bir kullanıcıya konum izni sormak,
        // henüz ne yapacağını bilmediği bir şey için izin istemek olurdu.
        window.Resumed += async (_, _) =>
        {
            if (_session.IsSignedIn) await _location.StartAsync();
        };

        // Uygulama gerçekten kapanıyor: hem döngü hem de ön plan servisi bırakılmalı,
        // yoksa kalıcı bildirim sahipsiz kalırdı.
        window.Destroying += async (_, _) => await _location.StopAsync();

        return window;
    }
}
