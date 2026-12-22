namespace Rota.Mobile.Services;

/// <summary>
/// Uygulama arka plandayken konum döngüsünün yaşamasını sağlayan platform kancası.
///
/// <para><b>Yalnızca Android.</b> Sistem, arka plana alınan uygulamanın zamanlayıcılarını
/// askıya alıyor; bu kanca olmadan <see cref="LocationReporter"/>'ın otuz saniyelik turu
/// sürücü telefonu cebine koyduğu anda duruyor. Android'de kalıcı bildirimli bir ön plan
/// servisi süreci ayakta tutuyor.</para>
///
/// <para><b>iOS'ta arka plan takibi yok ve olmayacak.</b> Burada bir zamanlar
/// <c>AllowsBackgroundLocationUpdates</c> ile çalışan bir <c>CLLocationManager</c> vardı;
/// App Review 1.0 (7) sürümünü Guideline 2.5.4'ten geri çevirdi: <c>UIBackgroundModes</c>
/// içinde "location" bildiren bir uygulamada, çalışan ve teslimat takibi <b>dışında</b>
/// kalıcı konum gerektiren bir özellik bulunmadığı sürece bu anahtar kabul edilmiyor —
/// ve bu uygulamada öyle bir özellik yok. Anahtar Info.plist'ten kaldırıldığında
/// <c>AllowsBackgroundLocationUpdates = true</c> zaten çalışma zamanında patlar; kod da
/// bu yüzden tamamen kaldırıldı, kapatılmış hâlde bırakılmadı. Ayrıntı ve kalıcı takip
/// isteyen müşteriler için dağıtım seçenekleri: <c>store/app-review-notes.md</c>.</para>
///
/// <para>iOS'ta sonuç: konum yalnızca uygulama ön plandayken bildiriliyor, bir de durum
/// geçişlerinde tek seferlik okunuyor (<see cref="LocationReader"/>). Uygulama arka plana
/// alındığında sistem döngüyü askıya alıyor, öne dönüldüğünde
/// <c>App.CreateWindow</c>'daki <c>Resumed</c> kancası yeniden başlatıyor.</para>
///
/// <para><b>Takip Android'de görünür:</b> kaldırılamayan bir bildirim. Sessiz arka plan
/// takibi bu kurulumla mümkün değil.</para>
/// </summary>
public sealed class BackgroundLocation
{
    /// <summary>
    /// Bu platformda arka plan takibi mümkün mü. <c>false</c> ise izin akışı "Her Zaman"
    /// iznini hiç istemiyor ve görev listesi arka plan uyarısını hiç göstermiyor
    /// (<see cref="LocationConsent"/>, <c>TasksPage.ShowLocationStateAsync</c>).
    /// </summary>
    public static bool IsSupported =>
#if ANDROID
        true;
#else
        false;
#endif

    public bool IsRunning { get; private set; }

    /// <summary>
    /// Arka plan takibini başlatır. İzinlerin alınmış olması çağıranın sorumluluğu
    /// (<see cref="LocationConsent"/>); burada izin istenmiyor.
    /// </summary>
    /// <returns>Platform kancası kuruldu mu. <c>false</c>, döngünün çalışmayacağı anlamına
    /// gelmiyor — yalnızca arka planda yaşayacağının garanti edilemediği.</returns>
    public Task<bool> StartAsync()
    {
        if (IsRunning) return Task.FromResult(true);

#if ANDROID
        try
        {
            LocationForegroundService.Start(Platform.AppContext);
            IsRunning = true;
        }
        catch (Exception e) when (e is Java.Lang.IllegalStateException or Java.Lang.SecurityException)
        {
            // Servis başlatılamadıysa (izin yok ya da sistem kısıtı) uygulama ön planda
            // çalışmaya devam etmeli. Burada patlamak, takibi hiç başlatmamak olurdu.
            IsRunning = false;
        }
#endif

        return Task.FromResult(IsRunning);
    }

    public Task StopAsync()
    {
        if (!IsRunning) return Task.CompletedTask;

#if ANDROID
        try { LocationForegroundService.Stop(Platform.AppContext); }
        catch (Exception e) when (e is Java.Lang.IllegalStateException or Java.Lang.SecurityException) { }
#endif

        IsRunning = false;
        return Task.CompletedTask;
    }
}
