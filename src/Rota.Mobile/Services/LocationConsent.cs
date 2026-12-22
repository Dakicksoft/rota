using Rota.Mobile.Pages;

namespace Rota.Mobile.Services;

/// <summary>
/// Konum izni istenmeden önce gösterilen açıklama ekranı ve verilen cevabın hafızası.
///
/// <para><b>Neden var:</b> Google Play'in Kullanıcı Verileri politikası, konum cihazdan çıkıyorsa
/// <b>sistem izin diyaloğundan önce</b> uygulamanın kendi ekranında bir açıklama göstermeyi zorunlu
/// tutuyor; hangi veri, ne için, nereye ve reddedilebildiği. Gizlilik politikasına bağlantı vermek
/// yetmiyor, ekranda yazması gerekiyor. Eksikliği kaydı askıya aldıran türden.</para>
///
/// <para>Sistem diyaloğu tek başına bunu karşılamıyor: "Rota Sürücü konumunuza erişmek istiyor"
/// cümlesi verinin nereye gittiğini söylemiyor — sürücü açısından fark, telefonun konumu bilmesiyle
/// dispeçin bilmesi arasındaki fark.</para>
///
/// <para>Cevap <see cref="Preferences"/> içinde saklanıyor, jetonların yanında değil: bu bir sır
/// değil ve çıkış yapıldığında silinmemeli — aynı telefonu kullanan sürücü ertesi gün yeniden giriş
/// yaptığında aynı soruyu ikinci kez görmemeli.</para>
/// </summary>
public sealed class LocationConsent
{
    /// <summary>Açıklama ve izin akışını tek sıraya sokan kilit; bkz. <see cref="EnsureAsync"/>.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    private const string Key = "rota-location-consent";
    private const string BackgroundAskedKey = "rota-location-background-asked";
    private const string Accepted = "accepted";
    private const string Refused = "refused";

    /// <summary>Sürücü açıklamayı gördü ve reddetti — bu sürümde bir daha sorulmuyor.</summary>
    public bool IsRefused => Read() == Refused;

    /// <summary>Açıklama daha önce gösterildi mi (cevap ne olursa olsun).</summary>
    public bool IsAnswered => Read() is Accepted or Refused;

    /// <summary>
    /// Arka plan izni verildi mi. Verilmemesi takibi bitirmiyor: uygulama ön plandayken
    /// bildirmeye devam ediyor, yalnızca sürücü telefonu cebine koyduğunda harita donuyor.
    /// Görev listesi bunu ayrı bir uyarıyla gösteriyor.
    ///
    /// <para><b>iOS'ta her zaman <c>false</c>:</b> orada arka plan takibi hiç yok ve "Her
    /// Zaman" izni hiç istenmiyor (bkz. <see cref="BackgroundLocation"/>, Guideline 2.5.4).
    /// Uyarıyı da o platformda göstermeyen taraf çağıran: <see cref="BackgroundLocation.IsSupported"/>.</para>
    /// </summary>
    public bool HasBackground { get; private set; }

    /// <summary>
    /// Takibin sürücüye görünür olduğu doğrulandı mı — Android'de bildirim izni, başka
    /// platformlarda sistemin kendi göstergesi.
    /// </summary>
    public bool HasNotification { get; private set; } = true;

    /// <summary>
    /// Konum kullanılabilir mi — gerekiyorsa önce açıklamayı, sonra sistem iznini göstererek.
    ///
    /// <para>Sıra önemli ve tersine çevrilemez: açıklama görülmeden sistem izni
    /// <b>istenmiyor</b>.</para>
    ///
    /// <para><b>Açıklamanın nasıl kapandığı platforma göre değişiyor.</b> Android'de "Şimdi
    /// değil" var; reddedilirse hiçbir izin istenmemiş oluyor, sürücü sistem diyaloğunu hiç
    /// görmüyor. iOS'ta tek çıkış "Devam" ve ardından sistem istemi geliyor — App Store
    /// 5.1.1(iv) açıklama ekranının izin istemini geciktirmesine ya da yerine geçmesine izin
    /// vermiyor. Yani <c>Refused</c> dalı iOS'ta hiç oluşmuyor: ret sistem isteminde veriliyor
    /// ve buradan yine <c>false</c> dönüyor, ama izin bir kez istenmiş oluyor.</para>
    /// </summary>
    public async Task<bool> EnsureAsync()
    {
        // Tek sıra: bu akış aynı anda iki kez çalışamaz.
        //
        // Görev listesi her görünür olduğunda StartAsync'i, o da burayı çağırıyor — ve açıklama
        // ekranının kendisi listeyi örtüp yeniden gösterdiği için ikinci çağrı, ilki daha cevap
        // beklerken geliyordu. Sonuç: üst üste açılmış iki açıklama ekranı. Sürücü birine cevap
        // veriyor, arkasında duran ikincisiyle karşılaşıyordu; izin verildikten sonra yeniden
        // "izin verir misiniz" diye soran bir uygulama.
        //
        // Sıra beklemenin ikinci faydası: MAUI'nin izin isteği eşzamanlı çağrıldığında istisna
        // atıyor. Bekleyen çağrı sırası geldiğinde durumu yeniden okuyor ve çoktan verilmiş bir
        // izni tekrar istemiyor.
        await _gate.WaitAsync();
        try
        {
            return await EnsureCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<bool> EnsureCoreAsync()
    {
        // Zaten verilmişse açıklamaya gerek yok: izin ekranını görmüş demektir ve her açılışta
        // aynı metni göstermek, kabul etmiş sürücüyü cezalandırmak olurdu.
        if (await IsGrantedAsync())
        {
            await EnsureNotificationAsync();
            await EnsureBackgroundAsync();
            return true;
        }

        if (IsRefused) return false;

        if (!IsAnswered)
        {
            var accepted = await DiscloseAsync();
            Write(accepted ? Accepted : Refused);

            if (!accepted) return false;
        }

        if (!await RequestAsync<Permissions.LocationWhenInUse>()) return false;

        await EnsureNotificationAsync();
        await EnsureBackgroundAsync();
        return true;
    }

    /// <summary>
    /// Takibi görünür kılan bildirim iznini ister.
    ///
    /// <para><b>Neden ayrı bir adım:</b> Android 13'ten beri bildirim izni de çalışma zamanında
    /// isteniyor ve istenmediğinde verilmemiş sayılıyor. Sonucu burada özel: ön plan servisi
    /// çalışmaya devam ediyor ama kalıcı bildirimi gölgeye hiç düşmüyor. Yani konum arka planda
    /// toplanırken sürücünün bunu gösteren bildirimi görmediği bir hâl mümkün — açıklama
    /// ekranının "kaldırılamayan bir bildirim görürsünüz" sözü de o hâlde tutulmamış oluyor.
    /// Manifestte iznin bulunması bunu çözmüyor; istenmesi gerekiyor.</para>
    ///
    /// <para><b>Arka plan izninden önce isteniyor.</b> Arka plan izni Android'de kullanıcıyı
    /// Ayarlar'a gönderiyor; bildirim istemini oraya gitmeden önce göstermek, uygulama içindeki
    /// iki diyaloğu yan yana tutuyor. Tersi sıra, sürücüyü Ayarlar'dan döndürüp bir istemle daha
    /// karşılardı.</para>
    ///
    /// <para><b>Reddedilirse takip bitmiyor</b> — konum izni ayrı ve verilmiş durumda. Ama sessizce
    /// sürdürmek tam olarak bu ekranın engellemek için var olduğu şey olurdu, o yüzden görev
    /// listesi ayrı bir uyarı gösteriyor.</para>
    /// </summary>
    private async Task EnsureNotificationAsync()
    {
        // Yalnızca Android'in sorunu: iOS'ta takibin göstergesi durum çubuğundaki konum simgesi
        // ve onu bildirim izni kapatmıyor. Burada izin istemek, iOS'ta hiç gerekmeyen bir istemi
        // göstermek ve desteklenmeyen platformlarda uyarıyı boş yere yakmak olurdu.
        if (DeviceInfo.Platform != DevicePlatform.Android)
        {
            HasNotification = true;
            return;
        }

        if (await IsNotificationGrantedAsync())
        {
            HasNotification = true;
            return;
        }

        // "En fazla bir kez" bayrağı yok, arka plan izninden farklı olarak: sistem, reddedilen
        // bildirim istemini kendisi bir daha göstermiyor ve istek uygulamadan hiçbir yere
        // götürmüyor. Saklanacak bir maliyet yok.
        HasNotification = await RequestAsync<Permissions.PostNotifications>();
    }

    /// <summary>Bildirim izni verilmiş mi — <b>sormadan</b>.</summary>
    public static async Task<bool> IsNotificationGrantedAsync()
    {
        if (DeviceInfo.Platform != DevicePlatform.Android) return true;

        try
        {
            return await Permissions.CheckStatusAsync<Permissions.PostNotifications>() == PermissionStatus.Granted;
        }
        catch (Exception e) when (e is FeatureNotSupportedException or PermissionException)
        {
            Warn<Permissions.PostNotifications>(e);
            return false;
        }
    }

    /// <summary>
    /// Arka plan iznini <b>en fazla bir kez</b> ister.
    ///
    /// <para>Ayrı bir adım olmak zorunda: Android 10'dan itibaren arka plan izni ön plan izni
    /// verildikten sonra ve ayrı olarak isteniyor, sistem kullanıcıyı ayarlara yönlendiriyor.
    /// iOS'ta da "Always", "When In Use"dan sonra ayrıca soruluyor.</para>
    ///
    /// <para><b>Reddedilirse takip bitmiyor</b>, ön planla sınırlı kalıyor — bu yüzden dönüş
    /// değeri <see cref="EnsureAsync"/>'in sonucunu belirlemiyor. Her açılışta yeniden sormak
    /// ise ayarlara gönderilip geri dönen sürücüyü uygulamadan soğuturdu; "soruldu" bilgisi
    /// bu yüzden saklanıyor. Geri dönüş yolu <see cref="Reset"/>.</para>
    /// </summary>
    private async Task EnsureBackgroundAsync()
    {
        // iOS'ta istenecek bir şey yok: arka plan takibi kaldırıldı (Guideline 2.5.4) ve
        // Info.plist'te NSLocationAlways* açıklamaları da yok. Yine de istenseydi MAUI
        // PermissionException atardı ve sürücü, karşılığı olmayan bir istem görürdü.
        if (!BackgroundLocation.IsSupported)
        {
            HasBackground = false;
            return;
        }

        if (await IsBackgroundGrantedAsync())
        {
            HasBackground = true;
            return;
        }

        if (ReadFlag(BackgroundAskedKey))
        {
            HasBackground = false;
            return;
        }

        // Koşullu derleme, çalışma zamanı kontrolünün yerine geçmiyor — onu tamamlıyor.
        // Yukarıdaki IsSupported kapısı bu satırın iOS'ta çalışmasını zaten engelliyor, ama
        // satırın derlemede *bulunması* yetiyor: bağlayıcı MAUI'nin LocationAlways'ini, o da
        // CLLocationManager.RequestAlwaysAuthorization'ı ikilide tutuyor. Apple'ın yükleme
        // taraması selector'ü ikilide görüp ITMS-90683 ile
        // NSLocationAlwaysAndWhenInUseUsageDescription açıklaması istiyor — Guideline 2.5.4'ten
        // dönen sürümle birlikte kaldırdığımız ve App Review'a "artık yok" diye bildirdiğimiz
        // anahtar (store/app-review-notes.md). Doğru cevap anahtarı geri koymak değil, API'yi
        // iOS ikilisine hiç sokmamak.
#if ANDROID
        HasBackground = await RequestAsync<Permissions.LocationAlways>();
        WriteFlag(BackgroundAskedKey);
#endif
    }

    private static async Task<bool> RequestAsync<T>() where T : Permissions.BasePermission, new()
    {
        try
        {
            return await Permissions.RequestAsync<T>() == PermissionStatus.Granted;
        }
        catch (Exception e) when (e is FeatureNotSupportedException or PermissionException)
        {
            Warn<T>(e);
            return false;
        }
    }

    /// <summary>
    /// İzin çağrısı istisna attı.
    ///
    /// <para><b>Bu genellikle kullanıcının reddi değil, yapılandırma hatasıdır.</b>
    /// <see cref="PermissionException"/>, istenen iznin Info.plist / manifest karşılığı
    /// eksik olduğunda geliyor ve sonucu "kullanıcı izin vermedi"den ayırt edilemiyor.
    /// Bir kez tam olarak bu oldu: MAUI'nin <c>LocationAlways</c>'i eski
    /// <c>NSLocationAlwaysUsageDescription</c> anahtarını da arıyor, o yokken hem istem
    /// hiç görünmüyor hem de "Her Zaman" seçili bir cihazda izin verilmemiş sayılıyordu.</para>
    ///
    /// <para>Sürücünün ekranına yansıtılmıyor — sahada yapabileceği bir şey yok — ama
    /// hata ayıklama derlemesinde cihaz günlüğüne düşüyor.</para>
    /// </summary>
    private static void Warn<T>(Exception e) =>
        System.Diagnostics.Debug.WriteLine(
            $"[LocationConsent] {typeof(T).Name} izni alınamadı: {e.GetType().Name} — {e.Message}. "
            + "PermissionException ise Info.plist/manifest girdisi eksik olabilir.");

    /// <summary>
    /// Arka plan izni verilmiş mi — <b>sormadan</b>. Arka planın olmadığı platformlarda
    /// (iOS/MacCatalyst) hep <c>false</c>: sorulacak bir izin yok, çağıran da bu durumu
    /// <see cref="BackgroundLocation.IsSupported"/> ile ayırıyor.
    /// </summary>
#if ANDROID
    public static async Task<bool> IsBackgroundGrantedAsync()
    {
        try
        {
            return await Permissions.CheckStatusAsync<Permissions.LocationAlways>() == PermissionStatus.Granted;
        }
        catch (Exception e) when (e is FeatureNotSupportedException or PermissionException)
        {
            Warn<Permissions.LocationAlways>(e);
            return false;
        }
    }
#else
    // Hiç istenmeyen iznin durumu da sorulmuyor: LocationAlways'e yapılan her başvuru —
    // istemek kadar okumak da — RequestAlwaysAuthorization'ı iOS ikilisine geri sokuyor
    // (gerekçe: EnsureBackgroundAsync). Bu yüzden burada platformun kendisi yerine
    // koşullu derleme var; IsSupported kontrolü bunu tek başına başaramaz.
    public static Task<bool> IsBackgroundGrantedAsync() => Task.FromResult(false);
#endif

    /// <summary>
    /// İzin verilmiş mi — <b>sormadan</b>. Teslimat anında konum okuyan yerler bunu kullanıyor:
    /// müşterinin kapısında, "Teslim ettim" düğmesine basıldığı anda beliren bir izin diyaloğu,
    /// izin isteyebilecek en kötü zamanlama.
    /// </summary>
    public static async Task<bool> IsGrantedAsync()
    {
        try
        {
            return await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>() == PermissionStatus.Granted;
        }
        catch (Exception e) when (e is FeatureNotSupportedException or PermissionException)
        {
            Warn<Permissions.LocationWhenInUse>(e);
            return false;
        }
    }

    /// <summary>
    /// Cevabı unutur; açıklama bir sonraki denemede yeniden gösterilir.
    ///
    /// <para>Görev listesindeki "konum kapalı" uyarısı bunu çağırıyor. Olmasaydı Android'de
    /// yanlışlıkla "Şimdi değil"e dokunan sürücü, uygulamayı silip yeniden kurmadan canlı
    /// takibi geri açamazdı — dispeçin dayandığı özelliği tek dokunuşla ve kalıcı olarak
    /// kaybetmek.</para>
    ///
    /// <para>iOS'ta cevap zaten hep "kabul" oluyor, ama sıfırlamanın işi orada bitmiyor:
    /// açıklama yeniden gösteriliyor ve izin bir kez daha isteniyor. Sistem daha önce
    /// reddedilmiş bir izni yeniden sormadığı için uyarı çubuğu ekranda kalıyor; devamını
    /// <c>TasksPage.OnEnableLocationTapped</c> Ayarlar'a bağlıyor.</para>
    /// </summary>
    public void Reset()
    {
        try
        {
            Preferences.Default.Remove(Key);
            // Arka plan sorusu da unutuluyor: yalnızca konum iznini geri açıp arka planı
            // kapalı bırakmak, sürücünün "açtım" sandığı ama haritanın yine donduğu bir
            // ara duruma yol açardı.
            Preferences.Default.Remove(BackgroundAskedKey);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException) { /* Tercih yazılamadı; soru yeniden sorulur. */ }
    }

    private static async Task<bool> DiscloseAsync()
    {
        var navigation = Shell.Current?.Navigation;
        if (navigation is null) return false;

        var page = new LocationConsentPage();
        await navigation.PushModalAsync(page);

        return await page.Answer;
    }

    private static string Read()
    {
        // Okunamayan tercih, cevaplanmamış sayılıyor: açıklamayı bir kez fazla göstermek,
        // izni açıklamasız istemekten iyi.
        try { return Preferences.Default.Get(Key, ""); }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException) { return ""; }
    }

    private static void Write(string value)
    {
        try { Preferences.Default.Set(Key, value); }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException) { /* Tercih yazılamadı; soru yeniden sorulur. */ }
    }

    private static bool ReadFlag(string key)
    {
        try { return Preferences.Default.Get(key, false); }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException) { return false; }
    }

    private static void WriteFlag(string key)
    {
        try { Preferences.Default.Set(key, true); }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException) { /* Tercih yazılamadı; soru yeniden sorulur. */ }
    }
}
