using System.ClientModel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OpenAI;
using Rota.Infrastructure.Ai;

namespace Rota.Tests.Ai;

/// <summary>
/// Asistanın gerçekten yanıt verdiğini doğrular — sağlayıcıya <b>canlı</b> istek atar.
///
/// <para><see cref="ExplicitAttribute"/>: normal test koşusunda çalışmaz. Ücretli bir çağrı
/// yapar ve ağ ister; CI'da kırmızı yanmasının sebebi kod değil, kota ya da bağlantı olurdu.
/// Anahtar/model/uç noktanın birlikte çalıştığından emin olmak istediğinizde elle koşun:</para>
///
/// <code>dotnet test --filter "FullyQualifiedName~ChatClientSmokeTests"</code>
///
/// <para>Yapılandırma <c>src/Rota.Api/appsettings.json</c>'dan okunur; yani uygulamanın
/// kullandığı ayarların ta kendisi sınanır.</para>
/// </summary>
[TestFixture]
[Explicit("Sağlayıcıya ücretli, canlı istek atar.")]
public sealed class ChatClientSmokeTests
{
    private static AiOptions ReadApiSettings()
    {
        // Test ikilisinden çözüm köküne çık: bin/Debug/net10.0 → tests/Rota.Tests → kök.
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Rota.slnx")))
            directory = directory.Parent;

        Assert.That(directory, Is.Not.Null, "Rota.slnx bulunamadı — çözüm kökü tespit edilemedi.");

        var path = Path.Combine(directory!.FullName, "src", "Rota.Api", "appsettings.json");
        Assert.That(File.Exists(path), $"appsettings.json bulunamadı: {path}");

        return AiOptions.Read(new ConfigurationBuilder().AddJsonFile(path).Build());
    }

    /// <summary>İstemci <c>AddCopilot</c> ile birebir aynı kurulur; fark testin değerini düşürürdü.</summary>
    private static IChatClient BuildClient(AiOptions options)
    {
        var openAi = new OpenAIClient(
            new ApiKeyCredential(options.ApiKey),
            new OpenAIClientOptions
            {
                Endpoint = options.Endpoint,
                NetworkTimeout = TimeSpan.FromSeconds(options.TimeoutSeconds),
            });

#pragma warning disable OPENAI001 // Responses istemcisi henüz deneysel işaretli.
        return options.ResolvedUseResponsesApi
            ? openAi.GetResponsesClient().AsIChatClient(options.ResolvedModel)
            : openAi.GetChatClient(options.ResolvedModel).AsIChatClient();
#pragma warning restore OPENAI001
    }

    private static async Task<AiOptions> ConfiguredAsync()
    {
        var options = ReadApiSettings();

        Assert.That(options.IsConfigured, Is.True,
            "Ai:ApiKey boş — asistan yapılandırılmamış.");

        await TestContext.Out.WriteLineAsync(
            $"sağlayıcı={options.Provider}  uç={options.Endpoint}  model={options.ResolvedModel}  " +
            $"responses={options.ResolvedUseResponsesApi}");

        return options;
    }

    [Test]
    public async Task Saglayici_gercek_bir_soruya_yanit_veriyor()
    {
        var options = await ConfiguredAsync();

        var response = await BuildClient(options).GetResponseAsync(
            "Yalnızca şu kelimeyi yaz, başka hiçbir şey yazma: hazir");

        await TestContext.Out.WriteLineAsync($"yanıt: {response.Text}");

        Assert.That(response.Text, Does.Contain("hazir").IgnoreCase);
    }

    [Test]
    public async Task Arac_cagirma_calisiyor()
    {
        // Asistanın tüm değeri araçlarla gerçek veriyi çekmesinde; model yanıt verse de araç
        // turu çalışmıyorsa copilot yalnızca sohbet eden bir kutu olurdu. Bu test, akıl yürüten
        // modelin /chat/completions üzerinde araç kabul etmemesi sorununun nöbetçisidir.
        var options = await ConfiguredAsync();

        var called = false;
        var tool = AIFunctionFactory.Create(
            () => { called = true; return "7"; },
            "bekleyen_sefer_sayisi",
            "Bugün bekleyen sefer sayısını döndürür.");

        // ChatOptions, CopilotService'in gönderdiğiyle birebir aynı olmalı — sıcaklığı burada
        // atlamak, "temperature bu modelde desteklenmiyor" hatasının testten kaçmasına yol açtı.
        var response = await BuildClient(options)
            .AsBuilder()
            .UseFunctionInvocation()
            .Build()
            .GetResponseAsync(
                "Bugün kaç sefer bekliyor? Aracı kullan ve yalnız sayıyı yaz.",
                new ChatOptions { Tools = [tool], Temperature = options.Temperature });

        await TestContext.Out.WriteLineAsync($"araç çağrıldı: {called} · yanıt: {response.Text}");

        Assert.Multiple(() =>
        {
            Assert.That(called, Is.True, "Model aracı hiç çağırmadı.");
            Assert.That(response.Text, Does.Contain("7"));
        });
    }
}
