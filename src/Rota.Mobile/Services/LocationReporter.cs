namespace Rota.Mobile.Services;

/// <summary>Tek seferlik konum okuma — durum geçişlerinde kullanılıyor.</summary>
public static class LocationReader
{
    /// <summary>
    /// Konumu okur; alınamazsa <c>(null, null)</c> döner.
    ///
    /// <para>Önce son bilinen konuma bakılıyor: teslimat kapısında yeni bir GPS kilidi
    /// beklemek sekiz saniye sürebiliyor ve sürücüyü müşterinin önünde bekletirdi. Son
    /// bilinen konum yoksa kısa süreli bir ölçüm deneniyor.</para>
    ///
    /// <para><b>İzin burada istenmiyor, yalnızca bakılıyor.</b> <see cref="Geolocation"/>
    /// çağrıları izin verilmemişse sistem diyaloğunu kendiliğinden açıyor — ve bu kod
    /// "Teslim ettim" düğmesine basıldığı anda çalışıyor. Müşterinin kapısında beliren bir
    /// izin diyaloğu hem izin istemek için en kötü zamanlama hem de açıklama ekranını
    /// atlamak olurdu. İzin yoksa konumsuz devam ediliyor; adımın kendisi zaten konumsuz
    /// da tamamlanabiliyor.</para>
    /// </summary>
    public static async Task<(double? Longitude, double? Latitude)> TryReadAsync(
        CancellationToken ct = default)
    {
        if (!await LocationConsent.IsGrantedAsync()) return (null, null);

        try
        {
            var location = await Geolocation.Default.GetLastKnownLocationAsync()
                           ?? await Geolocation.Default.GetLocationAsync(
                               new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(8)), ct);

            return location is null ? (null, null) : (location.Longitude, location.Latitude);
        }
        catch (Exception e) when (e is FeatureNotSupportedException or FeatureNotEnabledException
                                      or PermissionException or TaskCanceledException)
        {
            return (null, null);
        }
    }
}

/// <summary>
/// Sürücünün konumunu düzenli aralıkla sunucuya bildirir.
///
/// <para>Konsoldaki canlı harita ve müşterinin takip ekranı bunu kullanıyor. Bildirim
/// aralığı 30 saniye: daha sık göndermek, sekiz saatlik vardiyada pilin ve mobil verinin
/// karşılığı olmayan bir kısmını yakardı; daha seyrek göndermek haritayı işe yaramaz
/// hâle getirirdi.</para>
///
/// <para><b>Android'de arka planda da çalışıyor.</b> Süreci ayakta tutan platform kancası
/// <see cref="BackgroundLocation"/>'da: kalıcı bildirimli bir ön plan servisi. Döngünün
/// kendisi tek yerde — burada — kalıyor; ön plan ve arka plan için iki ayrı kod yolu,
/// yalnızca birinin test edildiği hâli kaçınılmaz yapardı.</para>
///
/// <para><b>iOS'ta takip ön planla sınırlı.</b> Arka plan konumu Guideline 2.5.4 nedeniyle
/// kaldırıldı (gerekçe <see cref="BackgroundLocation"/>'da): sürücü telefonu cebine
/// koyduğunda sistem bu döngüyü askıya alıyor, uygulama öne döndüğünde
/// <c>App.CreateWindow</c>'daki <c>Resumed</c> kancası yeniden başlatıyor. Aradaki boşlukta
/// dispeçin gördüğü konum donuyor — ama teslimat adımlarının konumu kaybolmuyor: durum
/// geçişleri konumu ayrıca ve tek seferlik okuyor (<see cref="LocationReader"/>).</para>
///
/// <para>Android'de arka plan izni ayrı ve reddedilebilir. Verilmezse bu döngü yine çalışıyor
/// ama uygulama arka plana alındığında sistem onu askıya alıyor: takip ön planla sınırlı
/// kalıyor. <see cref="LocationConsent.HasBackground"/> bunu söylüyor ve görev listesi ayrı bir
/// uyarıyla gösteriyor — dispeçin donmuş bir konuma güvenmemesi için sürücünün de bilmesi
/// gerekiyor.</para>
/// </summary>
public sealed class LocationReporter : IAsyncDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly DriverApi _api;
    private readonly LocationConsent _consent;
    private readonly BackgroundLocation _background;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public LocationReporter(DriverApi api, LocationConsent consent, BackgroundLocation background)
    {
        _api = api;
        _consent = consent;
        _background = background;
    }

    public bool IsRunning => _loop is { IsCompleted: false };

    /// <summary>
    /// Bildirimi başlatır. İzin yoksa önce açıklama ekranı, sonra sistem izni gösteriliyor
    /// (<see cref="LocationConsent"/>); ikisinden biri reddedilirse sessizce kapalı kalıyor.
    /// </summary>
    public async Task<bool> StartAsync()
    {
        // İzin akışı, döngü zaten çalışıyor olsa da işletiliyor. Önce "çalışıyorsa çık"
        // vardı ve yalnızca ARKA PLAN izni eksik olduğunda ortaya çıkan bir hatayı
        // gizliyordu: ön plan takibi çalıştığı için döngü açıktı, dolayısıyla görev
        // listesindeki "Aç" düğmesi hiçbir şey yapmıyordu — ne izin isteniyor, ne uyarı
        // kalkıyordu. Sürücü açısından düğme bozuktu.
        //
        // İzin verilmişken bu yol yalnızca bir durum kontrolü; her ekran dönüşünde
        // çalışması ucuz.
        if (!await _consent.EnsureAsync()) return false;

        // Arka plan izni sonradan verilmiş olabilir: kanca kurulu değilse burada kuruluyor.
        if (_consent.HasBackground) await _background.StartAsync();

        if (IsRunning) return true;

        _cts = new CancellationTokenSource();
        _loop = RunAsync(_cts.Token);
        return true;
    }

    public async Task StopAsync()
    {
        // Kanca her hâlükârda kapatılıyor: döngü hiç başlamamış olsa da Android servisi
        // önceki bir oturumdan kalmış olabilir ve kalıcı bildirim ekranda asılı kalırdı.
        await _background.StopAsync();

        if (_cts is null) return;

        await _cts.CancelAsync();

        try
        {
            if (_loop is not null) await _loop;
        }
        catch (OperationCanceledException)
        {
            // Beklenen: döngü iptalle bitiyor.
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            _loop = null;
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var (longitude, latitude) = await LocationReader.TryReadAsync(ct);

            if (longitude is { } lon && latitude is { } lat)
            {
                // Hata yutuluyor: kapsama dışında geçen her 30 saniyede kullanıcıya
                // uyarı göstermek uygulamayı kullanılamaz hâle getirirdi. Bir sonraki
                // tur zaten yeniden deniyor.
                await _api.ReportLocationAsync(lon, lat, ct: ct);
            }

            try
            {
                await Task.Delay(Interval, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
