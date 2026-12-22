using System.Net;
using System.Reflection;
using System.Text;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Microsoft.AspNetCore.Components.Authorization;
using Rota.ClientApp.Services.Identity;
using MudBlazor.Services;

namespace Rota.Tests.Components;

/// <summary>
/// Blazor bileşen testlerinin ortak kurulumu.
///
/// <para><b>Neden gerekli:</b> 101 sayfanın hiçbiri render edilerek sınanmamıştı. Bu
/// oturumda elle bulunan hataların çoğu tam olarak bu katmandaydı — yanlış gösterilen
/// tutar, eksik düğme, çevrilmemiş etiket, yanlış kurulmuş bağlantı. Hiçbiri birim
/// testinden görünmüyor, hepsi ekranı açınca görünüyordu.</para>
///
/// <para><b>Sahte HTTP, gerçek servis:</b> istemci servisleri gerçekten kayıtlı; yalnızca
/// altlarındaki <see cref="HttpClient"/> sahte. Böylece sayfanın veri yükleme yolu da
/// çalışıyor ve "boş cevapta patlıyor mu" gibi gerçek bir hata sınıfı kapsanıyor.</para>
/// </summary>
public abstract class ComponentTestBase : BunitContext
{
    /// <summary>Uçların döndüreceği gövdeler; yol parçasına göre eşleşir.</summary>
    private readonly Dictionary<string, string> _responses = new(StringComparer.OrdinalIgnoreCase);

    protected ComponentTestBase()
    {
        Services.AddMudServices();

        // MudBlazor açılışta ölçüm/observer çağrıları yapıyor; gevşek mod bunları
        // sessizce karşılıyor. Sıkı modda her sayfa JSInterop hatasıyla düşerdi.
        JSInterop.Mode = JSRuntimeMode.Loose;

        Services.AddSingleton<IHttpClientFactory>(new StubHttpClientFactory(_responses));

        // Kiota istemcisi (kimlik/hesap uçları) bunu istiyor; üretimdeki kurulumun
        // sahte HttpClient üzerine kurulmuş hâli.
        Services.AddScoped<IRequestAdapter>(sp => new HttpClientRequestAdapter(
            new AnonymousAuthenticationProvider(),
            httpClient: sp.GetRequiredService<IHttpClientFactory>().CreateClient("apiservice")));

        RegisterClientServices();

        // Kimlik durumu sağlayıcısı hem AuthenticationStateProvider hem ISignInManagement
        // rolünde; üretimdeki kayıt da aynı örneği iki arayüze bağlıyor.
        Services.AddScoped<AuthenticationStateProvider, CookieAuthenticationStateProvider>();
        Services.AddScoped(sp =>
            (ISignInManagement)sp.GetRequiredService<AuthenticationStateProvider>());
    }

    /// <summary>
    /// Öğeyi bulur ve tıklar; ikisi de çizim sırasının içinde yapılır.
    ///
    /// <para>Ayrı yapılırsa araya giren bir çizim olay numarasını eskitiyor ve tıklama
    /// <c>UnknownEventHandlerIdException</c> ile seyrek olarak düşüyordu.</para>
    /// </summary>
    protected static Task ClickAsync<TComponent>(
        IRenderedComponent<TComponent> cut, Func<IRenderedComponent<TComponent>, IElement> find)
        where TComponent : IComponent =>
        cut.InvokeAsync(() => find(cut).ClickAsync());

    /// <summary>
    /// İstemci sınıflarını yansımayla kaydeder.
    ///
    /// <para>Tek tek yazmak yerine taranıyor: yeni bir servis eklendiğinde bileşen
    /// testleri kendiliğinden çalışmaya devam etsin. Servislerin yapıcıları tek tip
    /// değil — kimi <c>IHttpClientFactory</c>, kimi <c>IJSRuntime</c> alıyor — bu yüzden
    /// ölçüt yapıcı imzası değil, "sayfadan enjekte edilebilecek sıradan bir sınıf olması".</para>
    ///
    /// <para>Bileşenler dışarıda: onları DI'dan değil bUnit render ediyor.</para>
    /// </summary>
    private void RegisterClientServices()
    {
        var assembly = typeof(Rota.ClientApp.Services.ApiLinkService).Assembly;

        foreach (var type in assembly.GetTypes())
        {
            if (type is not { IsClass: true, IsAbstract: false, IsPublic: true }) continue;
            if (type.IsGenericTypeDefinition) continue;
            if (typeof(IComponent).IsAssignableFrom(type)) continue;

            if (type.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length > 0)
                Services.AddScoped(type);
        }
    }

    /// <summary>Belirli bir yol için cevap gövdesi tanımlar.</summary>
    protected void OnGet(string pathContains, string json) => _responses[pathContains] = json;

    /// <summary>
    /// Yol eşleşmezse boş dizi/boş nesne döner. Amaç sayfayı "veri yok" hâlinde de
    /// ayakta tutmak: boş listede patlayan ekran gerçek bir hata.
    /// </summary>
    private sealed class StubHttpClientFactory(Dictionary<string, string> responses) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(new StubHandler(responses))
            {
                BaseAddress = new Uri("https://api.test.local"),
            };
    }

    private sealed class StubHandler(Dictionary<string, string> responses) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.PathAndQuery ?? "";

            var body = responses.FirstOrDefault(r => path.Contains(r.Key, StringComparison.OrdinalIgnoreCase)).Value
                       ?? DefaultBody(path);

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }

        /// <summary>Sayfalı uçlar nesne, diğerleri dizi bekliyor; ikisi de boş.</summary>
        private static string DefaultBody(string path) =>
            path.Contains("page=", StringComparison.OrdinalIgnoreCase)
                ? """{"items":[],"currentPage":1,"totalItems":0,"totalPages":0,"hasPreviousPage":false,"hasNextPage":false}"""
                : "[]";
    }
}
