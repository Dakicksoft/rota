using System.Net.Http.Json;
using Blazored.LocalStorage;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MudBlazor.Services;
using Rota.StoreApp;
using Rota.StoreApp.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

var options = builder.Configuration.GetSection("Store").Get<StoreOptions>() ?? new StoreOptions();

if (string.IsNullOrWhiteSpace(options.ApiBaseUrl))
    options.ApiBaseUrl = builder.HostEnvironment.BaseAddress;

builder.Services.AddSingleton(options);
builder.Services.AddBlazoredLocalStorage();
builder.Services.AddMudServices();
builder.Services.AddAuthorizationCore();

// Jeton taşıyıcısı tekil: HTTP işleyicisi kendi kapsamında kuruluyor ve kapsamlı bir
// kimlik sağlayıcısını oradan çözmek başka bir örnek verirdi (bkz. StoreTokenHolder).
builder.Services.AddSingleton<StoreTokenHolder>();
builder.Services.AddScoped<StoreAuthStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<StoreAuthStateProvider>());
builder.Services.AddScoped<StoreAuthHandler>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<CheckoutService>();

builder.Services.AddHttpClient("store", client => client.BaseAddress = new Uri(options.ApiBaseUrl))
    .AddHttpMessageHandler<StoreAuthHandler>();

var host = builder.Build();

// ── Mağaza çözümleme ──────────────────────────────────────────────────────────
// Portalla aynı sıra: alan adı → yol parçası → yapılandırmadaki anahtar. Tek dağıtım
// bütün mağazalara hizmet verebilsin diye; mağaza başına ayrı kurulum, elli mağazada
// elli dağıtım demekti.
await ResolveStoreAsync(host.Services, options);

await host.RunAsync();

static async Task ResolveStoreAsync(IServiceProvider services, StoreOptions options)
{
    var uri = new Uri(services.GetRequiredService<NavigationManager>().Uri);

    using var http = new HttpClient { BaseAddress = new Uri(options.ApiBaseUrl) };

    if (!uri.Host.Contains("localhost", StringComparison.OrdinalIgnoreCase)
        && await TryResolveAsync(http, $"/storefront/v1/store?host={Uri.EscapeDataString(uri.Host)}") is { } byHost)
    {
        Apply(options, byHost);
        return;
    }

    var slug = uri.AbsolutePath.Trim('/').Split('/').FirstOrDefault();

    if (!string.IsNullOrWhiteSpace(slug)
        && await TryResolveAsync(http, $"/storefront/v1/store?slug={Uri.EscapeDataString(slug)}") is { } bySlug)
    {
        Apply(options, bySlug);

        // Yol saklanıyor: uygulama içindeki bütün bağlantılar bunun önüne ekleniyor,
        // yoksa ilk tıklamada mağaza adresten düşüyor.
        options.PathSlug = bySlug.Slug;
    }

    // Hiçbiri tutmazsa yapılandırmadaki anahtar kalıyor. Anahtar mağazayı seçiyor ama
    // adını, para birimini ve açık/kapalı bilgisini taşımıyor; onlar sunucudan çekiliyor.
    // Çekilmezse başlıkta mağazanın adı yerine "Mağaza" yazıyordu — müşteri girdiği
    // sitenin hangi mağaza olduğunu göremiyordu.
    if (!string.IsNullOrWhiteSpace(options.StoreKey))
        await FillFromKeyAsync(options);
}

/// <summary>Yapılandırmadan gelen anahtarla mağazanın görünen bilgilerini tamamlar.</summary>
static async Task FillFromKeyAsync(StoreOptions options)
{
    try
    {
        using var http = new HttpClient { BaseAddress = new Uri(options.ApiBaseUrl) };
        http.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", options.StoreKey);

        var about = await http.GetFromJsonAsync<StoreAboutResponse>("/storefront/v1/about");

        if (about?.Store is not { } store) return;

        options.StoreName = store.Name;
        options.Currency = store.Currency;
        options.Online = store.Online;
    }
    catch (Exception e) when (e is HttpRequestException or NotSupportedException
                                  or System.Text.Json.JsonException)
    {
        // Bilgi çekilemezse vitrin yine açılıyor; yalnızca başlıkta genel ad görünüyor.
        // Anahtar geçerli olduğu sürece katalog ve sepet çalışmaya devam ediyor.
    }
}

static void Apply(StoreOptions options, StoreResolveResponse store)
{
    options.StoreKey = store.Key;
    options.StoreName = store.StoreName;
    options.Currency = store.Currency;
    options.Online = store.Online;
}

static async Task<StoreResolveResponse?> TryResolveAsync(HttpClient http, string path)
{
    try
    {
        var response = await http.GetAsync(path);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<StoreResolveResponse>()
            : null;
    }
    catch (HttpRequestException)
    {
        return null;
    }
}

internal sealed record StoreResolveResponse(
    string Key, string StoreName, string Slug, string Currency, bool Online);

internal sealed record StoreAboutResponse(StoreAboutDetail? Store);

internal sealed record StoreAboutDetail(string Name, string Slug, string Currency, bool Online);
