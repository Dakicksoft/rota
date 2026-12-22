using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Blazored.LocalStorage;
using Microsoft.AspNetCore.Components.Authorization;

namespace Rota.StoreApp.Services;

public sealed record StoreSession(
    string Token, DateTime ExpiresAt, Guid CustomerId, string Name, string Email, bool EmailVerified);

public sealed record StoreProfile(
    Guid CustomerId, string Name, string Email, bool EmailVerified, string CompanyName);

public sealed record LoginOutcome(bool Ok, string? Error = null);

/// <summary>
/// Oturum jetonunun HTTP katmanına açılan yüzü.
///
/// <para><b>Neden ayrı ve tekil:</b> jetonu başlığa ekleyen <c>StoreAuthHandler</c>'ı
/// <c>IHttpClientFactory</c> kendi kapsamında kuruyor. Kapsamlı (scoped) kimlik
/// sağlayıcısını oradan çözmek, arayüzün kullandığından <b>başka bir örnek</b> veriyordu:
/// o örneğin oturumu hiç okunmadığı için jeton hep boş kalıyor ve giriş yapılmış olmasına
/// rağmen istekler kimliksiz gidiyordu — sepet ve sipariş uçları müşteriyi tanımıyordu.
/// Aynı hata portalda da vardı ve orada bütün ekranları "Sunucuya ulaşılamadı" hâline
/// getiriyordu.</para>
///
/// <para>Tekil taşıyıcı iki kapsamın aynı jetonu görmesini garanti ediyor; jetonu
/// <see cref="StoreAuthStateProvider"/> yazıyor, işleyici yalnızca okuyor.</para>
/// </summary>
public sealed class StoreTokenHolder
{
    public string? Token { get; set; }
}

/// <summary>
/// Vitrinin kimlik durumu.
///
/// <para><b>Jeton neden localStorage'da:</b> vitrin bağımsız bir WebAssembly uygulaması
/// ve API'ye çapraz kaynaktan gidiyor; çerez tabanlı oturum burada işe yaramıyor. Jeton
/// her istekte <c>Customer-Token</c> başlığıyla gönderiliyor.</para>
///
/// <para>Süresi geçmiş jeton açılışta atılıyor: sunucuya sorup 401 almaktansa yerelde
/// bilinen bir gerçeği kullanmak, kullanıcıyı boş bir ekranda bekletmiyor.</para>
/// </summary>
public sealed class StoreAuthStateProvider(
    IHttpClientFactory httpClientFactory,
    ILocalStorageService storage,
    StoreTokenHolder tokens)
    : AuthenticationStateProvider
{
    private const string StorageKey = "rota-store-session";

    private static readonly ClaimsPrincipal Anonymous = new(new ClaimsIdentity());

    private StoreSession? _session;

    /// <summary>Oturum açıksa jeton; yoksa null.</summary>
    public string? Token => _session?.Token;

    public string? CustomerName => _session?.Name;

    private HttpClient Http => httpClientFactory.CreateClient("store");

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        if (_session is null) Remember(await ReadStoredAsync());

        if (_session is null) return new AuthenticationState(Anonymous);

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, _session.CustomerId.ToString()),
            new Claim(ClaimTypes.Name, _session.Name),
            new Claim(ClaimTypes.Email, _session.Email),
        ], "store");

        return new AuthenticationState(new ClaimsPrincipal(identity));
    }

    public async Task<LoginOutcome> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        HttpResponseMessage response;

        try
        {
            response = await Http.PostAsJsonAsync(
                "/storefront/v1/auth/login", new { Email = email, Password = password }, ct);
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

        var session = await response.Content.ReadFromJsonAsync<StoreSession>(ct);
        if (session is null) return new LoginOutcome(false, "Giriş yapılamadı. Tekrar deneyin.");

        await ApplyAsync(session, ct);
        return new LoginOutcome(true);
    }

    private async Task ApplyAsync(StoreSession session, CancellationToken ct)
    {
        Remember(session);
        await storage.SetItemAsync(StorageKey, session, ct);
        NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
    }

    /// <summary>Oturumu hem burada hem HTTP katmanının gördüğü taşıyıcıda günceller.</summary>
    private void Remember(StoreSession? session)
    {
        _session = session;
        tokens.Token = session?.Token;
    }

    /// <summary>
    /// Self-servis kayıt. Başarılıysa oturum da açılıyor — kayıttan sonra kullanıcıyı
    /// aynı bilgileri bir kez daha yazacağı giriş ekranına göndermek gereksiz bir adım.
    /// </summary>
    public async Task<LoginOutcome> RegisterAsync(
        string name, string email, string password, string? phone, CancellationToken ct = default)
    {
        HttpResponseMessage response;

        try
        {
            response = await Http.PostAsJsonAsync("/storefront/v1/auth/register",
                new { Name = name, Email = email, Password = password, Phone = phone }, ct);
        }
        catch (HttpRequestException)
        {
            return new LoginOutcome(false, "Sunucuya ulaşılamadı. Bağlantınızı kontrol edip tekrar deneyin.");
        }

        if (!response.IsSuccessStatusCode)
        {
            // Sunucu "bu e-posta zaten kayıtlı" ya da parola kuralı gibi düzeltilebilir
            // gerekçeler döndürüyor; onları kendi genel cümlemizle değiştirmek,
            // kullanıcıyı neyi düzelteceğini bilmeden bırakırdı.
            var message = await ReadErrorAsync(response, ct);
            return new LoginOutcome(false, message ?? "Kayıt tamamlanamadı. Bilgilerinizi kontrol edin.");
        }

        var session = await response.Content.ReadFromJsonAsync<StoreSession>(ct);
        if (session is null) return new LoginOutcome(false, "Kayıt tamamlanamadı. Tekrar deneyin.");

        await ApplyAsync(session, ct);
        return new LoginOutcome(true);
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        // Sunucudaki jetonu da iptal ediyoruz: yalnızca yerelden silmek, çalınmış bir
        // jetonun 30 gün daha geçerli kalması demekti.
        try { await Http.PostAsync("/storefront/v1/auth/logout", null, ct); }
        catch (HttpRequestException) { /* çevrimdışıysa yerelden silmek yine de doğru */ }

        Remember(null);
        await storage.RemoveItemAsync(StorageKey, ct);
        NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
    }

    public async Task<StoreProfile?> GetProfileAsync(CancellationToken ct = default)
    {
        try { return await Http.GetFromJsonAsync<StoreProfile>("/storefront/v1/auth/me", ct); }
        catch (HttpRequestException) { return null; }
    }

    private async Task<StoreSession?> ReadStoredAsync()
    {
        try
        {
            var stored = await storage.GetItemAsync<StoreSession>(StorageKey);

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
