using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Blazored.LocalStorage;
using Microsoft.AspNetCore.Components.Authorization;

namespace Rota.PortalApp.Services;

public sealed record PortalSession(
    string Token, DateTime ExpiresAt, Guid CustomerId, string Name, string Email, bool EmailVerified);

public sealed record PortalProfile(
    Guid CustomerId, string Name, string Email, bool EmailVerified, string CompanyName);

public sealed record LoginOutcome(bool Ok, string? Error = null);

/// <summary>
/// Portalın kimlik durumu.
///
/// <para><b>Jeton neden localStorage'da:</b> portal bağımsız bir WebAssembly uygulaması
/// ve API'ye çapraz kaynaktan gidiyor; çerez tabanlı oturum burada işe yaramıyor. Jeton
/// her istekte <c>Customer-Token</c> başlığıyla gönderiliyor.</para>
///
/// <para>Süresi geçmiş jeton açılışta atılıyor: sunucuya sorup 401 almaktansa yerelde
/// bilinen bir gerçeği kullanmak, kullanıcıyı boş bir ekranda bekletmiyor.</para>
/// </summary>
public sealed class PortalAuthStateProvider(
    IHttpClientFactory httpClientFactory,
    ILocalStorageService storage,
    PortalTokenHolder tokens)
    : AuthenticationStateProvider
{
    private const string StorageKey = "rota-portal-session";

    private static readonly ClaimsPrincipal Anonymous = new(new ClaimsIdentity());

    private PortalSession? _session;

    /// <summary>Oturum açıksa jeton; yoksa null.</summary>
    public string? Token => _session?.Token;

    public string? CustomerName => _session?.Name;

    private HttpClient Http => httpClientFactory.CreateClient("portal");

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        if (_session is null) Remember(await ReadStoredAsync());

        if (_session is null) return new AuthenticationState(Anonymous);

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, _session.CustomerId.ToString()),
            new Claim(ClaimTypes.Name, _session.Name),
            new Claim(ClaimTypes.Email, _session.Email),
        ], "portal");

        return new AuthenticationState(new ClaimsPrincipal(identity));
    }

    public async Task<LoginOutcome> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        HttpResponseMessage response;

        try
        {
            response = await Http.PostAsJsonAsync(
                "/portal/v1/auth/login", new { Email = email, Password = password }, ct);
        }
        catch (HttpRequestException)
        {
            return new LoginOutcome(false, "Sunucuya ulaşılamadı. Bağlantınızı kontrol edip tekrar deneyin.");
        }

        if (!response.IsSuccessStatusCode)
        {
            // Sunucu neden reddettiğini söylüyor (hatalı bilgi, kilitli hesap, askıya
            // alınmış hesap). O metni gizleyip kendi cümlemizi yazmak, kullanıcıyı
            // 15 dakika bekleyeceğini bilmeden bırakırdı.
            var message = await ReadErrorAsync(response, ct);
            return new LoginOutcome(false, message ?? "Giriş yapılamadı. Bilgilerinizi kontrol edin.");
        }

        var session = await response.Content.ReadFromJsonAsync<PortalSession>(ct);
        if (session is null) return new LoginOutcome(false, "Giriş yapılamadı. Tekrar deneyin.");

        Remember(session);
        await storage.SetItemAsync(StorageKey, session, ct);
        NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());

        return new LoginOutcome(true);
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        // Sunucudaki jetonu da iptal ediyoruz: yalnızca yerelden silmek, çalınmış bir
        // jetonun 30 gün daha geçerli kalması demekti.
        try { await Http.PostAsync("/portal/v1/auth/logout", null, ct); }
        catch (HttpRequestException) { /* çevrimdışıysa yerelden silmek yine de doğru */ }

        Remember(null);
        await storage.RemoveItemAsync(StorageKey, ct);
        NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
    }

    /// <summary>Oturumu hem burada hem HTTP katmanının gördüğü taşıyıcıda günceller.</summary>
    private void Remember(PortalSession? session)
    {
        _session = session;
        tokens.Token = session?.Token;
    }

    public async Task<PortalProfile?> GetProfileAsync(CancellationToken ct = default)
    {
        try { return await Http.GetFromJsonAsync<PortalProfile>("/portal/v1/auth/me", ct); }
        catch (HttpRequestException) { return null; }
    }

    private async Task<PortalSession?> ReadStoredAsync()
    {
        try
        {
            var stored = await storage.GetItemAsync<PortalSession>(StorageKey);

            if (stored is null) return null;

            if (stored.ExpiresAt <= DateTime.UtcNow)
            {
                await storage.RemoveItemAsync(StorageKey);
                return null;
            }

            return stored;
        }
        catch
        {
            // Bozuk ya da eski biçimli kayıt: oturumsuz devam etmek, açılışta hata
            // göstermekten iyi.
            return null;
        }
    }

    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var payload = await response.Content.ReadFromJsonAsync<ErrorPayload>(ct);
            return string.IsNullOrWhiteSpace(payload?.Error) ? null : payload.Error;
        }
        catch
        {
            return null;
        }
    }

    private sealed record ErrorPayload(string? Error);
}

/// <summary>
/// Oturum jetonunun HTTP katmanına açılan yüzü.
///
/// <para><b>Neden ayrı ve tekil:</b> jetonu başlığa ekleyen <see cref="PortalAuthHandler"/>'ı
/// <c>IHttpClientFactory</c> kendi kapsamında kuruyor. Kapsamlı (scoped) kimlik
/// sağlayıcısını oradan çözmek, arayüzün kullandığından <b>başka bir örnek</b> veriyordu:
/// o örneğin oturumu hiç okunmadığı için jeton hep boş kalıyor, giriş yapılmış olmasına
/// rağmen tek bir veri isteği bile kimlik taşımıyordu. Ekranda görünen şey "Sunucuya
/// ulaşılamadı" — oysa sunucu ulaşılabilir, istek kimliksiz gidiyordu.</para>
///
/// <para>Tekil taşıyıcı iki kapsamın aynı jetonu görmesini garanti ediyor; jetonu
/// <see cref="PortalAuthStateProvider"/> yazıyor, işleyici yalnızca okuyor.</para>
/// </summary>
public sealed class PortalTokenHolder
{
    public string? Token { get; set; }
}

/// <summary>
/// Her isteğe portal anahtarını ve varsa müşteri jetonunu ekler.
///
/// <para>Anahtar kiracıyı seçiyor ve giriş yapılmamışken de gerekli — giriş ucunun
/// kendisi bile hangi şirkette arama yapacağını ondan öğreniyor.</para>
/// </summary>
public sealed class PortalAuthHandler(
    PortalTokenHolder tokens, PortalOptions options) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.PortalKey);

        if (tokens.Token is { Length: > 0 } token)
            request.Headers.TryAddWithoutValidation("Customer-Token", token);

        return await base.SendAsync(request, cancellationToken);
    }
}

/// <summary>Portalın dağıtım ayarları.</summary>
public sealed class PortalOptions
{
    /// <summary>API kökü.</summary>
    public string ApiBaseUrl { get; set; } = "";

    /// <summary>
    /// Hangi şirketin portalı olduğunu belirleyen anahtar (<c>portal_...</c>).
    /// Şirket ayarları ekranından alınır. Gizli bir sır değil — yetkiyi giriş veriyor.
    /// </summary>
    public string PortalKey { get; set; } = "";
}
