using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Microsoft.Kiota.Serialization.Json;
using Rota.Api.Client;
using Rota.Api.Client.Models;
using Rota.ClientApp.Services.Identity;
using Rota.ClientApp.Services.JsInterop;

namespace Rota.Tests.ClientApp;

/// <summary>
/// Açılışta oturumun geri kazanılması.
///
/// <para>Sağlayıcı eskiden her hatayı yutup kullanıcıyı oturumsuz sayıyordu. Yeni sürüm
/// yayınlandıktan sonraki ilk açılışta API henüz hazır değilse ya da ağ bir an takılırsa
/// oturumu açık kullanıcı giriş ekranına yollanıyor, sonraki denemede geri dönülüyordu —
/// adres çubuğunun gidip gelmesinin sebebi buydu. Burada sınanan ayrım: sunucunun "bu
/// kullanıcı yok" demesi ile hiç cevap verememesi aynı şey değil.</para>
/// </summary>
[TestFixture]
public sealed class SessionRestoreTests
{
    private const string ProfileJson = """
        {"userId":"3f2b1c40-0000-4000-8000-000000000001","username":"ayse",
         "email":"ayse@ornek.com","timeZoneId":"Europe/Istanbul"}
        """;

    /// <summary>Profil ucunun ne yapacağını testin belirlediği aktarım katmanı.</summary>
    private sealed class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond());
    }

    /// <summary>
    /// JS köprüsü. Çevrimiçilik ve IndexedDB okuması buradan geldiği için testler
    /// "önbellekte profil var mı" durumunu bu sınıf üzerinden kuruyor.
    /// </summary>
    private sealed class FakeJs(bool online, string? cachedProfileJson) : IJSRuntime
    {
        public List<string> Calls { get; } = new();

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add(identifier);

            object? result = identifier switch
            {
                "onlineStatusInterop.getOnlineStatus" => online,
                "indexedDbStorage.getData" => cachedProfileJson is null
                    ? null
                    : System.Text.Json.JsonSerializer.Deserialize<TValue>(cachedProfileJson,
                        new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)),
                _ => null,
            };

            return ValueTask.FromResult(result is TValue typed ? typed : default!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    /// <summary>
    /// Kiota çözümleyicileri süreç genelinde bir kez kaydediliyor; üretimde bunu
    /// DependencyInjection yapıyor, testte de yapılmazsa gövde hiç ayrıştırılmaz.
    /// </summary>
    [OneTimeSetUp]
    public void RegisterKiotaSerializers()
    {
        ApiClientBuilder.RegisterDefaultSerializer<JsonSerializationWriterFactory>();
        ApiClientBuilder.RegisterDefaultDeserializer<JsonParseNodeFactory>();
    }

    private static (CookieAuthenticationStateProvider Provider, FakeJs Js) Build(
        Func<HttpResponseMessage> respond, bool online = true, string? cached = null)
    {
        var js = new FakeJs(online, cached);

        var services = new ServiceCollection();
        services.AddSingleton<IJSRuntime>(js);
        services.AddSingleton<IndexedDbCache>();
        services.AddSingleton<OnlineStatusInterop>();

        var adapter = new HttpClientRequestAdapter(
            new AnonymousAuthenticationProvider(),
            httpClient: new HttpClient(new StubHandler(respond))
            {
                BaseAddress = new Uri("https://api.test.local"),
            });

        var provider = new CookieAuthenticationStateProvider(
            new ApiClient(adapter), new UserProfileStore(), services.BuildServiceProvider());

        return (provider, js);
    }

    private static HttpResponseMessage Ok() => new(HttpStatusCode.OK)
    {
        Content = new StringContent(ProfileJson, Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage Status(HttpStatusCode code) => new(code)
    {
        Content = new StringContent("", Encoding.UTF8, "application/json"),
    };

    [Test]
    public async Task SignedInUser_IsAuthenticated()
    {
        var (provider, _) = Build(Ok);

        var state = await provider.GetAuthenticationStateAsync();

        Assert.That(state.User.Identity?.IsAuthenticated, Is.True);
    }

    [Test]
    public async Task Unauthorized_SignsTheUserOut()
    {
        // Sunucunun kesin cevabı; bayat profille oturumu ayakta tutmak yanlış olur.
        var (provider, _) = Build(() => Status(HttpStatusCode.Unauthorized), cached: ProfileJson);

        var state = await provider.GetAuthenticationStateAsync();

        Assert.That(state.User.Identity?.IsAuthenticated, Is.False);
    }

    [Test]
    public async Task Unauthorized_ForgetsTheCachedProfile()
    {
        var (provider, js) = Build(() => Status(HttpStatusCode.Unauthorized), cached: ProfileJson);

        await provider.GetAuthenticationStateAsync();

        Assert.That(js.Calls, Does.Contain("indexedDbStorage.deleteData"));
    }

    [Test]
    public async Task ServerNotReadyYet_KeepsTheSessionFromCache()
    {
        // Yeni sürümün ilk açılışı: API henüz ayakta değil. Bu "çıkış yaptın" demek değil.
        var (provider, _) = Build(() => Status(HttpStatusCode.ServiceUnavailable), cached: ProfileJson);

        var state = await provider.GetAuthenticationStateAsync();

        Assert.That(state.User.Identity?.IsAuthenticated, Is.True,
            "geçici sunucu hatası kullanıcıyı giriş ekranına atmamalı");
    }

    [Test]
    public async Task NetworkFailure_KeepsTheSessionFromCache()
    {
        var (provider, _) = Build(
            () => throw new HttpRequestException("bağlantı koptu"), cached: ProfileJson);

        var state = await provider.GetAuthenticationStateAsync();

        Assert.That(state.User.Identity?.IsAuthenticated, Is.True);
    }

    [Test]
    public async Task Offline_KeepsTheSessionFromCache()
    {
        // Önbellek zaten yazılıyordu ama hiç okunmuyordu; çevrimdışı kullanıcı oturumsuz sayılırdı.
        var (provider, _) = Build(Ok, online: false, cached: ProfileJson);

        var state = await provider.GetAuthenticationStateAsync();

        Assert.That(state.User.Identity?.IsAuthenticated, Is.True);
    }

    [Test]
    public async Task TransientFailureWithoutCache_StaysSignedOut()
    {
        // Elde profil yoksa uydurulacak bir oturum da yok.
        var (provider, _) = Build(() => Status(HttpStatusCode.BadGateway), cached: null);

        var state = await provider.GetAuthenticationStateAsync();

        Assert.That(state.User.Identity?.IsAuthenticated, Is.False);
    }
}
