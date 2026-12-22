using Microsoft.Extensions.Logging;
using Rota.Mobile.Pages;
using Rota.Mobile.Services;
using ZXing.Net.Maui.Controls;

namespace Rota.Mobile;

public static class MauiProgram
{
    /// <summary>Üretim API'si. Yayın derlemesinin bağlandığı tek adres.</summary>
    private const string Production = "https://api.rota.solutions";

    /// <summary>
    /// Sunucu adresi.
    ///
    /// <para>Android öykünücüsü <c>localhost</c>'u kendi içi sanıyor; geliştirme makinesine
    /// <c>10.0.2.2</c> üzerinden ulaşıyor. Bu ayrımı yapmamak, "neden bağlanmıyor" diye saatler
    /// harcatan klasik tuzak.</para>
    ///
    /// <para><b>O dal yalnızca hata ayıklama derlemesinde.</b> Yayın derlemesinde koşulun kendisi
    /// yok, çünkü <c>DeviceType.Virtual</c> bir çalışma zamanı kontrolü: yayınlanan paket bir
    /// öykünücüde açıldığında <c>10.0.2.2</c>'ye gitmeye çalışırdı. Mağaza incelemesi çoğu zaman
    /// tam olarak orada çalışıyor ve göreceği şey, bağlanamayan bir uygulama olurdu.</para>
    /// </summary>
    private static string ApiBaseUrl =>
#if DEBUG
        DeviceInfo.DeviceType != DeviceType.Virtual
            ? Production
            // iOS simülatörü Mac'in ağını paylaşıyor: localhost doğrudan geliştirme makinesi.
            // Bu dal yokken simülatörde açılan hata ayıklama derlemesi canlı API'ye gidiyordu.
            : DeviceInfo.Platform == DevicePlatform.Android
                ? "https://10.0.2.2:7342"
                : "https://localhost:7342";
#else
        Production;
#endif

    public static MauiApp CreateMauiApp()
    {
        // Metin alanlarının native kaplamasını kaldırıyor: alanın görünümünü saran Border
        // çiziyor, platformun ayrıca bir kenarlık ya da alt çizgi eklemesi tasarımın üstüne
        // ikinci bir çizgi bindiriyordu.
        Controls.FieldLook.Apply();

        var builder = MauiApp.CreateBuilder();

        builder
            .UseMauiApp<App>()
            .UseBarcodeReader()
            .ConfigureFonts(fonts =>
            {
                // Geist: konsol ve web ile aynı yazı tipi, marka iki yüzde aynı sesle konuşsun.
                // Mono yalnızca kodlar için (takip no, plaka): karakterler karışmıyor,
                // 0/O ve 1/I telefonda okunurken ayırt ediliyor. Lisans: SIL OFL 1.1.
                fonts.AddFont("Geist-Regular.ttf", "GeistRegular");
                fonts.AddFont("Geist-SemiBold.ttf", "GeistSemibold");
                fonts.AddFont("GeistMono-Medium.ttf", "GeistMono");
            });

        builder.Services.AddSingleton(new RotaApiOptions { BaseUrl = ApiBaseUrl });
        builder.Services.AddSingleton(SecureStorage.Default);

        builder.Services
            .AddHttpClient("rota", (sp, client) =>
            {
                client.BaseAddress = new Uri(sp.GetRequiredService<RotaApiOptions>().BaseUrl);
                // Kapsama dışında beklemek uygulamayı kilitliyor; istek makul sürede
                // pes edip "bağlanılamadı" demeli.
                client.Timeout = TimeSpan.FromSeconds(20);
            })
#if DEBUG
            // Geliştirme sunucusunun sertifikası kendinden imzalı. Bu gevşetme YALNIZCA
            // hata ayıklama derlemesinde: yayın derlemesinde sertifika doğrulaması
            // olduğu gibi çalışıyor, aksi hâlde araya girme saldırısına açık olurdu.
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback =
                    HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
            })
#endif
            ;

        builder.Services.AddSingleton<DriverSession>();
        builder.Services.AddSingleton<DriverApi>();
        builder.Services.AddSingleton<LocationConsent>();
        builder.Services.AddSingleton<BackgroundLocation>();
        builder.Services.AddSingleton<LocationReporter>();

        // LocationConsentPage kayıtlı değil: tek kullanımlık bir kalıcı ekran ve onu
        // LocationConsent kendisi kuruyor. Kaydetmek, uygulama ömrü boyunca yaşayan bir kaba
        // bir kerelik bir sayfayı koymak olurdu.
        builder.Services.AddTransient<LoginPage>();
        builder.Services.AddTransient<ChangePasswordPage>();
        builder.Services.AddTransient<TasksPage>();
        builder.Services.AddTransient<TripPage>();
        builder.Services.AddTransient<LoadingPage>();
        builder.Services.AddTransient<ChatPage>();
        builder.Services.AddTransient<TaskDetailPage>();
        builder.Services.AddTransient<ProofPage>();
        builder.Services.AddTransient<ScannerPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
