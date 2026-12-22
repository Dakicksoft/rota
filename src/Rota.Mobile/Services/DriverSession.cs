using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Rota.Mobile.Services;

/// <summary>Uygulamanın hangi sunucuya bağlanacağı.</summary>
public sealed class RotaApiOptions
{
    public string BaseUrl { get; set; } = "";
}

/// <summary>
/// Sürücünün oturumu.
///
/// <para><b>Jeton neden SecureStorage'da:</b> telefon kaybolduğunda ya da başkasının eline
/// geçtiğinde düz dosyadaki bir jeton doğrudan operasyona erişim demek. SecureStorage
/// Android'de Keystore, iOS'ta Keychain kullanıyor.</para>
///
/// <para>Sürücü her sefer giriş yapmamalı: vardiya başında bir kez giriyor ve gün boyu
/// açık kalıyor. Jetonun süresi dolduğunda yenileme jetonuyla sessizce tazeleniyor;
/// yenileme de tutmazsa oturum kapanıyor ve giriş ekranına dönülüyor.</para>
/// </summary>
public sealed class DriverSession
{
    private const string AccessKey = "rota-driver-access";
    private const string RefreshKey = "rota-driver-refresh";
    private const string ExpiresKey = "rota-driver-expires";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _factory;
    private readonly ISecureStorage _storage;

    private string? _accessToken;
    private string? _refreshToken;
    private DateTimeOffset _expiresAt;

    public DriverSession(IHttpClientFactory factory, ISecureStorage storage)
    {
        _factory = factory;
        _storage = storage;
    }

    /// <summary>Giriş yapmış sürücünün kaydı; oturum yoksa null.</summary>
    public DriverProfile? Profile { get; private set; }

    public bool IsSignedIn => !string.IsNullOrEmpty(_accessToken);

    private HttpClient Http => _factory.CreateClient("rota");

    /// <summary>
    /// Jetonlar cihaza yazılamadıysa buradaki metin dolu olur; yazıldıysa null.
    ///
    /// <para>Doluysa oturum yalnızca uygulama açık kaldığı sürece sürüyor, yani sürücü her
    /// açılışta yeniden giriş yapıyor. Mağaza metni bunun tersini söylüyor ("vardiya başında
    /// bir kez giriş"), bu yüzden fark edilmeden kalması gereken bir durum değil.</para>
    /// </summary>
    public string? StorageError { get; private set; }

    /// <summary>Açılışta saklanan jetonu okur ve hâlâ geçerliyse profili tazeler.</summary>
    public async Task<bool> RestoreAsync(CancellationToken ct = default)
    {
        try
        {
            _accessToken = await _storage.GetAsync(AccessKey);
            _refreshToken = await _storage.GetAsync(RefreshKey);

            var expires = await _storage.GetAsync(ExpiresKey);

            // InvariantCulture: yazma tarafıyla aynı. TryParse varsayılan olarak cihazın
            // yerel ayarını kullanıyor ve "O" biçimi her yerelde aynı çözümlenmiyor;
            // çözümlenemeyen tarih MinValue oluyor, yani jeton varken bile "süresi dolmuş"
            // sayılıp yenileme isteğine düşülüyor.
            _expiresAt = DateTimeOffset.TryParse(
                expires, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed
                : DateTimeOffset.MinValue;

            // Okunan şeyi yazmak, "hiç saklanmamış" ile "saklanmış ama sunucu reddetti"
            // arasındaki farkı görünür kılıyor. İkisi aynı ekrana çıkıyor (giriş) ama
            // sebepleri ve çözümleri tamamen farklı.
            Log(string.IsNullOrEmpty(_accessToken)
                ? "saklanmış jeton yok — oturum açılmamış ya da yazma başarısız olmuştu"
                : $"saklanmış jeton okundu, son kullanma {_expiresAt:O}");
        }
        catch (Exception e)
        {
            // Bozuk ya da erişilemeyen kayıt: oturumsuz açılmak, hata ekranı göstermekten iyi.
            Log($"jeton okunamadı — {e.GetType().Name}: {e.Message}");
            Clear();
            return false;
        }

        if (string.IsNullOrEmpty(_accessToken)) return false;

        var ok = await LoadProfileAsync(ct);

        // Jeton vardı ama profil gelmedi: ya sunucu jetonu reddetti (parola değişikliği,
        // süresi dolmuş yenileme jetonu) ya da ağ yoktu. Sürücü ikisinde de giriş ekranı
        // görüyor; hangisi olduğunu bilmeden bakmak, olmayan bir hatayı aramak demek.
        if (!ok) Log("jeton vardı ama profil alınamadı — sunucu reddetti ya da ağ yok");

        return ok;
    }

    public async Task<Outcome> SignInAsync(string email, string password, CancellationToken ct = default)
    {
        HttpResponseMessage response;

        try
        {
            // useCookies gönderilmiyor: yerel uygulama çerez taşıyamıyor, jeton modu gerekiyor.
            response = await Http.PostAsJsonAsync("/login", new { email, password }, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return Outcome.Fail("Sunucuya ulaşılamadı. Bağlantınızı kontrol edip tekrar deneyin.");
        }

        if (!response.IsSuccessStatusCode)
        {
            // 401 burada iki şey olabiliyor: yanlış bilgi ya da doğrulanmamış e-posta.
            // İkisini ayırt edemediğimiz için ikisini de kapsayan bir cümle veriliyor;
            // yalnızca "hatalı parola" demek, e-postasını onaylamamış sürücüyü parolasını
            // sıfırlamaya iterdi.
            return Outcome.Fail(response.StatusCode == System.Net.HttpStatusCode.Unauthorized
                ? "Giriş yapılamadı. E-posta ve parolanızı kontrol edin; hesabınız doğrulanmamış olabilir."
                : "Giriş yapılamadı. Lütfen tekrar deneyin.");
        }

        var token = await ReadTokenAsync(response, ct);
        if (token is null) return Outcome.Fail("Sunucudan beklenen yanıt gelmedi.");

        await StoreAsync(token, ct);

        return await LoadProfileAsync(ct)
            ? Outcome.Success
            // Kimlik doğru ama bu hesap bir sürücüye bağlı değil. Jetonu saklamak,
            // kullanıcıyı her açılışta aynı boş ekranla karşılamak olurdu.
            : await SignOutAndFailAsync("Bu hesap bir sürücüye bağlı değil. Yöneticinizle görüşün.", ct);
    }

    /// <summary>
    /// Sürücünün kendi parolasını belirlemesi.
    ///
    /// <para>Başarılıysa profil tazeleniyor: geçici parola kısıtı sunucuda kalktı ve
    /// uygulamanın da bunu görmesi gerekiyor — yoksa sürücü parolasını değiştirdikten
    /// sonra bile parola ekranında kalırdı.</para>
    /// </summary>
    public async Task<Outcome> ChangePasswordAsync(
        string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var token = await GetAccessTokenAsync(ct);

        // Jeton yoksa iki ayrı durum var: sunucu yenilemeyi reddetti (oturum gerçekten bitti)
        // ya da sunucuya hiç ulaşılamadı. İkincisinde "oturumunuz kapanmış" demek sürücüyü
        // boşuna yeniden girişe yolluyordu; bağlantı gelince aynı ekrandan devam edebilmeli.
        if (token is null)
            return Outcome.Fail(_refreshUnreachable
                ? "Sunucuya ulaşılamadı. Bağlantınızı kontrol edip tekrar deneyin."
                : "Oturumunuz kapanmış. Yeniden giriş yapın.");

        HttpResponseMessage response;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/driver/v1/password")
            {
                Content = JsonContent.Create(new { currentPassword, newPassword }, options: Json),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            response = await Http.SendAsync(request, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return Outcome.Fail("Sunucuya ulaşılamadı. Bağlantınızı kontrol edip tekrar deneyin.");
        }

        if (!response.IsSuccessStatusCode)
        {
            // 422: sunucu gerekçeyi yazıyor (mevcut parola hatalı, kural sağlanmadı).
            // Kendi cümlemizi koymak, hangisi olduğunu sürücüden saklardı.
            var error = await ReadErrorAsync(response, ct);
            return Outcome.Fail(error ?? "Parola değiştirilemedi. Tekrar deneyin.");
        }

        await LoadProfileAsync(ct);

        return Outcome.Success;
    }

    public async Task SignOutAsync(CancellationToken ct = default)
    {
        Clear();

        try
        {
            _storage.Remove(AccessKey);
            _storage.Remove(RefreshKey);
            _storage.Remove(ExpiresKey);
        }
        catch
        {
            // Silinemese bile bellekteki oturum kapandı; uygulama kilitli kalmamalı.
        }

        await Task.CompletedTask;
    }

    /// <summary>
    /// İstek başlığına konacak jeton. Süresi dolmak üzereyse önce yenileniyor —
    /// teslimat anında "oturumunuz doldu" görmek en kötü zamanlama.
    /// </summary>
    public async Task<string?> GetAccessTokenAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_accessToken)) return null;

        // Bir dakikalık pay: istek yolda giderken sürenin dolmasını engelliyor.
        if (_expiresAt > DateTimeOffset.UtcNow.AddMinutes(1)) return _accessToken;

        return await RefreshAsync(ct) ? _accessToken : null;
    }

    /// <summary>Son jeton yenilemesi sunucuya ulaşamadığı için mi başarısız oldu.</summary>
    private bool _refreshUnreachable;

    private async Task<bool> RefreshAsync(CancellationToken ct)
    {
        _refreshUnreachable = false;
        if (string.IsNullOrEmpty(_refreshToken)) return false;

        try
        {
            var response = await Http.PostAsJsonAsync("/refresh", new { refreshToken = _refreshToken }, ct);
            if (!response.IsSuccessStatusCode) return false;

            var token = await ReadTokenAsync(response, ct);
            if (token is null) return false;

            await StoreAsync(token, ct);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            // Çevrimdışıyken oturumu kapatmıyoruz: sürücü tünelden çıkınca devam etmeli.
            _refreshUnreachable = true;
            return false;
        }
    }

    private async Task<bool> LoadProfileAsync(CancellationToken ct)
    {
        try
        {
            var token = await GetAccessTokenAsync(ct);
            if (token is null) return false;

            using var request = new HttpRequestMessage(HttpMethod.Get, "/driver/v1/me");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var response = await Http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return false;

            Profile = await response.Content.ReadFromJsonAsync<DriverProfile>(Json, ct);
            return Profile is not null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return false;
        }
    }

    private static async Task<TokenResponse?> ReadTokenAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try { return await response.Content.ReadFromJsonAsync<TokenResponse>(Json, ct); }
        catch (Exception e) when (e is JsonException or NotSupportedException) { return null; }
    }

    /// <summary>Sunucunun yazdığı hata metni; okunamazsa null (çağıran kendi cümlesini koyar).</summary>
    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var payload = await response.Content.ReadFromJsonAsync<ErrorPayload>(Json, ct);
            return string.IsNullOrWhiteSpace(payload?.Error) ? null : payload.Error;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private sealed record ErrorPayload(string? Error);

    private async Task StoreAsync(TokenResponse token, CancellationToken ct)
    {
        _accessToken = token.AccessToken;
        _refreshToken = token.RefreshToken;
        _expiresAt = DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn);

        try
        {
            await _storage.SetAsync(AccessKey, token.AccessToken);
            await _storage.SetAsync(RefreshKey, token.RefreshToken);
            // "O" biçimi ve InvariantCulture: okuma tarafı da aynısını kullanıyor. Cihazın
            // yerel ayarına bırakılan bir tarih, Türkçe yerelde yazılıp başka bir yerelde
            // okunduğunda sessizce çözümlenemiyor ve oturum "süresi dolmuş" sayılıyor.
            await _storage.SetAsync(ExpiresKey, _expiresAt.ToString("O", CultureInfo.InvariantCulture));

            StorageError = null;
        }
        catch (Exception e)
        {
            // Oturum yalnızca uygulama açık kaldığı sürece sürecek. Girişi reddetmemenin
            // gerekçesi duruyor — saklanamadı diye sürücüyü çalışamaz hâle getirmek olmaz —
            // ama SESSİZ kalmasının gerekçesi yoktu: uygulama her açılışta giriş istiyordu
            // ve sebebi hiçbir yerde yazmıyordu. Hata artık nesnede duruyor ve loglanıyor.
            StorageError = $"{e.GetType().Name}: {e.Message}";
            Log($"jeton saklanamadı — {StorageError}");
        }
    }

    /// <summary>
    /// Konsola yazar. <c>Debug.WriteLine</c> değil: bu sorunun kendisi yalnızca yayın
    /// derlemesinde denendiğinde görüldü ve <c>Debug</c> orada hiçbir şey yazmıyor —
    /// yani tam da ihtiyaç duyulan yerde susan bir günlük.
    /// </summary>
    private static void Log(string message) => Console.WriteLine($"[Rota.Session] {message}");

    private async Task<Outcome> SignOutAndFailAsync(string error, CancellationToken ct)
    {
        await SignOutAsync(ct);
        return Outcome.Fail(error);
    }

    private void Clear()
    {
        _accessToken = null;
        _refreshToken = null;
        _expiresAt = DateTimeOffset.MinValue;
        Profile = null;
    }
}
