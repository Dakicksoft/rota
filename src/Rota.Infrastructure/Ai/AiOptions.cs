using Microsoft.Extensions.Configuration;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Ai;

/// <summary>
/// Asistan ayarları — <c>Ai</c> yapılandırma bölümü.
///
/// <para><b>Tek bölüm, tek istemci:</b> sağlayıcı başına ayrı ayar sınıfı ve ayrı istemci
/// yazmıyoruz. OpenAI, Anthropic ve Google'ın üçü de aynı sohbet protokolünü (OpenAI chat
/// completions) konuşuyor; aradaki tek fark uç nokta, anahtar ve model adı. Bu üçü buradan
/// gelir, geri kalanını <c>Microsoft.Extensions.AI</c> halleder.</para>
/// </summary>
public sealed class AiOptions
{
    public const string Section = "Ai";

    /// <summary>Hangi sağlayıcı kullanılacak.</summary>
    public LLMProvider Provider { get; set; } = LLMProvider.OpenAI;

    /// <summary>Sağlayıcı API anahtarı. Boşsa asistan devre dışıdır (uygulama yine açılır).</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>Model adı. Boşsa sağlayıcının varsayılanı kullanılır.</summary>
    public string? Model { get; set; }

    /// <summary>
    /// Uç nokta. Boşsa sağlayıcının bilinen ucu kullanılır. Kendi vekil sunucunuzu ya da
    /// OpenAI uyumlu başka bir servisi (Azure OpenAI, Ollama, OpenRouter, vLLM) buraya yazarak
    /// kod değiştirmeden bağlayabilirsiniz.
    /// </summary>
    public string? BaseUrl { get; set; }

    /// <summary>
    /// Modelin araç çağırma turlarında takılıp kalmaması için üst sınır. Asistan okuma
    /// yeteneklerini zincirleyebilir; makul bir sınır maliyeti ve gecikmeyi kontrol altında tutar.
    /// </summary>
    public int MaxToolCallIterations { get; set; } = 5;

    /// <summary>
    /// Tek bir model çağrısının ağ zaman aşımı. Akıl yürüten modeller araç turlarıyla birlikte
    /// dakikalar sürebiliyor; SDK'nın 100 saniyelik varsayılanı bunun için kısa.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 180;

    /// <summary>
    /// OpenAI'nin <c>/responses</c> ucu mu kullanılsın, klasik <c>/chat/completions</c> mı?
    /// <c>null</c> ise otomatik seçilir (bkz. <see cref="ResolvedUseResponsesApi"/>).
    /// </summary>
    public bool? UseResponsesApi { get; set; }

    /// <summary>
    /// Yanıt sıcaklığı. <c>null</c> (varsayılan) ise parametre hiç gönderilmez.
    ///
    /// <para><b>Neden varsayılanı boş:</b> akıl yürüten modeller sıcaklık kabul etmiyor —
    /// gönderildiğinde sağlayıcı "Unsupported parameter: 'temperature' is not supported with
    /// this model" diyerek HTTP 400 döndürüyor. Asistan tam olarak bu yüzden yanıt vermiyordu.
    /// Belirleyicilik bu modellerde zaten adım adım akıl yürütmeden geliyor; klasik bir model
    /// kullananlar <c>Ai:Temperature: 0</c> yazarak eski davranışa dönebilir.</para>
    /// </summary>
    public float? Temperature { get; set; }

    /// <summary>
    /// Hangi ucun kullanılacağının kararı.
    ///
    /// <para><b>Neden gerekli:</b> akıl yürüten modeller (GPT-5 ailesi) <c>/chat/completions</c>
    /// üzerinde araç çağırmayı kabul etmiyor — sağlayıcı "function tools with reasoning_effort
    /// are not supported ... use /v1/responses" diyerek HTTP 400 döndürüyor. Asistanın tüm işi
    /// araçlarla gerçek veriyi çekmek olduğundan, OpenAI'de varsayılan <c>/responses</c>.</para>
    ///
    /// <para>Anthropic ve Google'ın OpenAI uyumlu katmanları yalnız <c>/chat/completions</c>
    /// sunuyor; kendi adresini veren kurulumlar (vekil sunucu, Ollama, vLLM) da genellikle
    /// öyle. Bu yüzden otomatik seçim <b>hedef sunucuya</b> bakar: yalnız OpenAI'nin kendi
    /// alan adına gidiliyorsa <c>/responses</c> der.</para>
    ///
    /// <para><b>Neden ayarın dolu olup olmamasına değil de adrese bakılıyor:</b> "BaseUrl
    /// doluysa vekil sunucudur" varsayımı, <c>Ai:BaseUrl</c>'e OpenAI'nin kendi adresini
    /// yazan kullanıcıyı sessizce <c>/chat/completions</c>'a düşürürdü — doğru değeri yazmak
    /// asistanı bozardı. Adresi elle yazmak ile boş bırakmak aynı sonucu vermeli.</para>
    /// </summary>
    public bool ResolvedUseResponsesApi =>
        UseResponsesApi ?? Endpoint.Host.Equals("api.openai.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>Anahtar girilmiş mi? Girilmemişse asistan hiç çağrı yapmadan açıklama döner.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

    /// <summary>Çözülmüş uç nokta.</summary>
    public Uri Endpoint => AiProviders.ResolveEndpoint(Provider, BaseUrl);

    /// <summary>Çözülmüş model adı.</summary>
    public string ResolvedModel =>
        string.IsNullOrWhiteSpace(Model) ? AiProviders.DefaultModel(Provider) : Model.Trim();

    /// <summary>Yapılandırmanın <c>Ai</c> bölümünü okur; bölüm yoksa varsayılanlar geçerlidir.</summary>
    public static AiOptions Read(IConfiguration configuration) =>
        configuration.GetSection(Section).Get<AiOptions>() ?? new AiOptions();
}

/// <summary>
/// Sağlayıcıya özgü bilinen değerler.
///
/// <para>Üçü de OpenAI sohbet protokolünü sunuyor — Anthropic ve Google kendi uçlarında
/// OpenAI uyumlu bir katman yayınlıyor. Bu yüzden sağlayıcı eklemek bir sınıf yazmak değil,
/// buraya iki satır eklemek demek.</para>
/// </summary>
internal static class AiProviders
{
    public static Uri DefaultEndpoint(LLMProvider provider) => provider switch
    {
        LLMProvider.Anthropic => new Uri("https://api.anthropic.com/v1"),
        LLMProvider.Google => new Uri("https://generativelanguage.googleapis.com/v1beta/openai"),
        _ => new Uri("https://api.openai.com/v1"),
    };

    public static string DefaultModel(LLMProvider provider) => provider switch
    {
        LLMProvider.Anthropic => "claude-sonnet-5",
        LLMProvider.Google => "gemini-2.5-pro",
        _ => "gpt-5.6-terra",
    };

    /// <summary>
    /// Yapılandırılan adresi kullanılabilir bir uca çevirir.
    ///
    /// <para><b>Bu metot bir hatanın onarımı:</b> yapılandırmada <c>https://api.openai.com</c>
    /// yazıyordu ve OpenAI SDK'sı <c>Endpoint</c> değerini olduğu gibi kök kabul ettiği için
    /// istekler <c>/chat/completions</c> adresine gidip 404 alıyordu — asistanın "yanıt
    /// veremiyor" demesinin tek sebebi buydu. Yalnız host verilmişse sürüm ekini biz ekliyoruz;
    /// yol içeren adresler (vekil sunucular) olduğu gibi bırakılıyor.</para>
    /// </summary>
    public static Uri ResolveEndpoint(LLMProvider provider, string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured) ||
            !Uri.TryCreate(configured.Trim(), UriKind.Absolute, out var uri))
            return DefaultEndpoint(provider);

        return uri.AbsolutePath is "" or "/"
            ? new Uri(uri, DefaultEndpoint(provider).AbsolutePath)
            : uri;
    }
}
