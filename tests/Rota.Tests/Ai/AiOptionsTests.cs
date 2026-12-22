using Microsoft.Extensions.Configuration;
using Rota.Domain.Enums;
using Rota.Infrastructure.Ai;

namespace Rota.Tests.Ai;

/// <summary>
/// Asistan yapılandırması.
///
/// <para>Buradaki asıl test <see cref="Kok_adrese_surum_eki_eklenir"/>: asistan üretimde
/// hiç çalışmıyordu, çünkü uç nokta olarak <c>https://api.openai.com</c> veriliyordu ve
/// OpenAI SDK'sı bu değeri olduğu gibi kök kabul edip istekleri <c>/chat/completions</c>
/// adresine gönderiyordu — cevap 404, kullanıcıya görünen ise "Asistan şu anda yanıt
/// veremiyor." idi.</para>
/// </summary>
[TestFixture]
public sealed class AiOptionsTests
{
    private static AiOptions Read(params (string Key, string Value)[] settings) =>
        AiOptions.Read(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s =>
                new KeyValuePair<string, string?>(s.Key, s.Value)))
            .Build());

    // ── Uç nokta ────────────────────────────────────────────────────────────

    [Test]
    public void Kok_adrese_surum_eki_eklenir()
    {
        var options = Read(("Ai:BaseUrl", "https://api.openai.com"));

        Assert.That(options.Endpoint.ToString(), Is.EqualTo("https://api.openai.com/v1"));
    }

    [Test]
    public void Sondaki_egik_cizgi_de_kok_sayilir()
    {
        var options = Read(("Ai:BaseUrl", "https://api.openai.com/"));

        Assert.That(options.Endpoint.ToString(), Is.EqualTo("https://api.openai.com/v1"));
    }

    [Test]
    public void Yol_iceren_adres_oldugu_gibi_kullanilir()
    {
        // Vekil sunucular ve OpenAI uyumlu servisler kendi yollarını taşır; onlara sürüm eki
        // eklemek adresi bozar.
        var options = Read(("Ai:BaseUrl", "https://vekil.sirket.local/openai/v1"));

        Assert.That(options.Endpoint.ToString(), Is.EqualTo("https://vekil.sirket.local/openai/v1"));
    }

    [Test]
    public void Adres_verilmezse_saglayicinin_bilinen_ucu_kullanilir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Read().Endpoint.ToString(),
                Is.EqualTo("https://api.openai.com/v1"));

            Assert.That(Read(("Ai:Provider", "Anthropic")).Endpoint.ToString(),
                Is.EqualTo("https://api.anthropic.com/v1"));

            // Google'ın OpenAI uyumlu katmanı /v1'de değil; /v1 verilirse 404 döner.
            Assert.That(Read(("Ai:Provider", "Google")).Endpoint.ToString(),
                Is.EqualTo("https://generativelanguage.googleapis.com/v1beta/openai"));
        });
    }

    [Test]
    public void Bozuk_adres_saglayici_varsayilanina_duser()
    {
        // Yanlış yazılmış bir adres yüzünden uygulamanın açılışta patlaması, asistanın
        // çalışmamasından daha kötü.
        var options = Read(("Ai:BaseUrl", "bu bir adres değil"));

        Assert.That(options.Endpoint.ToString(), Is.EqualTo("https://api.openai.com/v1"));
    }

    // ── Anahtar ve model çözümleme ──────────────────────────────────────────

    [Test]
    public void Anahtar_model_ve_saglayici_okunur()
    {
        var options = Read(
            ("Ai:Provider", "Anthropic"), ("Ai:ApiKey", "sk-test"), ("Ai:Model", "model-x"));

        Assert.Multiple(() =>
        {
            Assert.That(options.Provider, Is.EqualTo(LLMProvider.Anthropic));
            Assert.That(options.ApiKey, Is.EqualTo("sk-test"));
            Assert.That(options.ResolvedModel, Is.EqualTo("model-x"));
            Assert.That(options.IsConfigured, Is.True);
        });
    }

    [Test]
    public void Anahtar_yoksa_yapilandirilmamis_sayilir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Read().IsConfigured, Is.False);
            Assert.That(Read(("Ai:ApiKey", "   ")).IsConfigured, Is.False);
        });
    }

    [Test]
    public void Model_verilmezse_saglayici_varsayilani_kullanilir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Read(("Ai:Provider", "Anthropic")).ResolvedModel, Is.EqualTo("claude-sonnet-5"));
            Assert.That(Read(("Ai:Provider", "Google")).ResolvedModel, Is.EqualTo("gemini-2.5-pro"));
        });
    }

    [Test]
    public void Varsayilan_sinirlar_makul()
    {
        var options = Read();

        Assert.Multiple(() =>
        {
            // Sınırsız araç turu, model döngüye girdiğinde faturayı büyütür.
            Assert.That(options.MaxToolCallIterations, Is.GreaterThan(0).And.LessThanOrEqualTo(10));
            // SDK'nın 100sn varsayılanı, araç zincirleyen bir tur için kısa.
            Assert.That(options.TimeoutSeconds, Is.GreaterThanOrEqualTo(120));
        });
    }

    // ── Hangi uç: /responses mı, /chat/completions mı ────────────────────────

    [Test]
    public void OpenAI_varsayilaninda_responses_ucu_secilir()
    {
        // Akıl yürüten modeller /chat/completions üzerinde araç çağıramıyor; sağlayıcı
        // "use /v1/responses" diyerek 400 döndürüyor. Asistan araçsız işe yaramaz.
        Assert.That(Read().ResolvedUseResponsesApi, Is.True);
    }

    [Test]
    public void Anthropic_ve_Google_chat_completions_kullanir()
    {
        // İkisinin de OpenAI uyumlu katmanı yalnız /chat/completions sunuyor.
        Assert.Multiple(() =>
        {
            Assert.That(Read(("Ai:Provider", "Anthropic")).ResolvedUseResponsesApi, Is.False);
            Assert.That(Read(("Ai:Provider", "Google")).ResolvedUseResponsesApi, Is.False);
        });
    }

    [Test]
    public void Kendi_adresini_veren_kurulum_chat_completions_kullanir()
    {
        // Vekil sunucu, Ollama, vLLM: genellikle /responses uygulamıyorlar.
        Assert.That(
            Read(("Ai:BaseUrl", "http://localhost:11434/v1")).ResolvedUseResponsesApi,
            Is.False);
    }

    [TestCase("https://api.openai.com")]
    [TestCase("https://api.openai.com/v1")]
    [TestCase("https://API.OpenAI.com/v1")]
    public void OpenAI_adresi_elle_yazilirsa_da_responses_secilir(string adres)
    {
        // Adresi elle yazmak, boş bırakmakla aynı sonucu vermeli. Eskiden karar "BaseUrl dolu
        // mu" sorusuna bağlıydı; doğru adresi yazan kullanıcı sessizce /chat/completions'a
        // düşüyor ve akıl yürüten modelle araç çağıramıyordu.
        Assert.That(Read(("Ai:BaseUrl", adres)).ResolvedUseResponsesApi, Is.True);
    }

    [Test]
    public void Ayar_otomatik_secimi_ezer()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Read(("Ai:UseResponsesApi", "false")).ResolvedUseResponsesApi, Is.False);
            Assert.That(
                Read(("Ai:Provider", "Anthropic"), ("Ai:UseResponsesApi", "true"))
                    .ResolvedUseResponsesApi,
                Is.True);
        });
    }

    [Test]
    public void Sicaklik_varsayilan_olarak_gonderilmez()
    {
        // Akıl yürüten modeller sıcaklık kabul etmiyor: "Unsupported parameter: 'temperature'
        // is not supported with this model" → HTTP 400. Sabit 0 göndermek asistanı öldürüyordu.
        Assert.That(Read().Temperature, Is.Null);
    }

    [Test]
    public void Sicaklik_istenirse_ayarlanabilir()
    {
        Assert.That(Read(("Ai:Temperature", "0")).Temperature, Is.EqualTo(0f));
    }
}
