using System.Net.Http.Json;
using Blazored.LocalStorage;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MudBlazor.Services;
using Rota.PortalApp;
using Rota.PortalApp.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// Dağıtım ayarları wwwroot/appsettings.json'dan geliyor.
var options = builder.Configuration.GetSection("Portal").Get<PortalOptions>() ?? new PortalOptions();

// Boş bırakılırsa portalın barındırıldığı adres kullanılır — API ile aynı kökten
// yayınlanan kurulumlarda ek ayar gerekmiyor.
if (string.IsNullOrWhiteSpace(options.ApiBaseUrl))
    options.ApiBaseUrl = builder.HostEnvironment.BaseAddress;

builder.Services.AddSingleton(options);
builder.Services.AddBlazoredLocalStorage();
builder.Services.AddMudServices();
builder.Services.AddAuthorizationCore();

// Jeton taşıyıcısı tekil: HTTP işleyicisi kendi kapsamında kuruluyor ve kapsamlı bir
// kimlik sağlayıcısını oradan çözmek başka bir örnek verirdi (bkz. PortalTokenHolder).
builder.Services.AddSingleton<PortalTokenHolder>();
builder.Services.AddScoped<PortalAuthStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<PortalAuthStateProvider>());
builder.Services.AddScoped<PortalAuthHandler>();
builder.Services.AddScoped<ShipmentService>();

builder.Services.AddHttpClient("portal", client => client.BaseAddress = new Uri(options.ApiBaseUrl))
    .AddHttpMessageHandler<PortalAuthHandler>();

var host = builder.Build();

// ── Kiracı çözümleme ──────────────────────────────────────────────────────────
// Sıra: alan adı → yol parçası → yapılandırmadaki anahtar. Tek dağıtım üç kurulumu
// da destekliyor:
//
//   musteri.abclojistik.com            kendi markasında adres isteyen kurumsal müşteri
//   portal.rota.solutions/abc-lojistik çoğunluk; DNS işi yok
//   appsettings.json → PortalKey       tek kiracıya özel dağıtım
//
// Uygulama kurulduktan SONRA yapılıyor: adres çubuğunu okumak için NavigationManager
// gerekiyor ve o ancak burada hazır. PortalKey değiştirilebilir olduğu için istek
// başlığını ekleyen işleyici yeni değeri görüyor.
await ResolveTenantAsync(host.Services, options);

await host.RunAsync();

static async Task ResolveTenantAsync(IServiceProvider services, PortalOptions options)
{
    var uri = new Uri(services.GetRequiredService<NavigationManager>().Uri);

    using var http = new HttpClient { BaseAddress = new Uri(options.ApiBaseUrl) };

    // Alan adı önce. localhost gibi geliştirme adreslerinde eşleşme beklenmiyor;
    // sonuçsuz kalırsa sessizce yol parçasına düşülüyor.
    if (!uri.Host.Contains("localhost", StringComparison.OrdinalIgnoreCase)
        && await TryResolveAsync(http, $"/portal/v1/tenant?host={Uri.EscapeDataString(uri.Host)}") is { } byHost)
    {
        options.PortalKey = byHost;
        return;
    }

    var slug = uri.AbsolutePath.Trim('/').Split('/').FirstOrDefault();

    if (!string.IsNullOrWhiteSpace(slug)
        && await TryResolveAsync(http, $"/portal/v1/tenant?slug={Uri.EscapeDataString(slug)}") is { } bySlug)
    {
        options.PortalKey = bySlug;
    }

    // Hiçbiri tutmazsa yapılandırmadaki anahtar olduğu gibi kalıyor. O da boşsa portal
    // "bu adres bir firmaya bağlı değil" diyor — sessizce yanlış kiracıya bağlanmaktansa
    // açıkça durmalı.
}

static async Task<string?> TryResolveAsync(HttpClient http, string path)
{
    try
    {
        var response = await http.GetAsync(path);
        if (!response.IsSuccessStatusCode) return null;

        return (await response.Content.ReadFromJsonAsync<TenantResponse>())?.Key;
    }
    catch (HttpRequestException)
    {
        // API'ye ulaşılamıyorsa yapılandırmadaki anahtara düşülüyor; portal en azından
        // tek kiracılı kurulumda çalışmaya devam etsin.
        return null;
    }
}

internal sealed record TenantResponse(string Key, string CompanyName, string Slug);
