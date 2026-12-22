using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Common;

namespace Rota.Infrastructure.Compliance;

public sealed class VknLookupSettings
{
    public const string Key = "VknLookup";

    /// <summary>Kapalıyken hiçbir dış istek gitmez; unvanı kullanıcı elle yazar.</summary>
    public bool Enabled { get; set; }

    /// <summary>GİB İnternet Vergi Dairesi kökü.</summary>
    public string BaseUrl { get; set; } = "https://ivd.gib.gov.tr";

    /// <summary>
    /// GİB'den alınan sabit oturum anahtarı ve kullanıcı kimliği.
    ///
    /// <para>Bu uç anonim sorguya kapalı: anahtarsız istek
    /// "Predefined sessionId or userId does not match" ile reddediliyor. Değerler
    /// GİB ile yapılan sabit oturum anlaşmasından gelir; tahmin edilerek ya da
    /// paylaşılan örneklerden alınarak kullanılamaz.</para>
    /// </summary>
    public string? SessionKey { get; set; }

    public string? UserId { get; set; }

    /// <summary>
    /// Zaman aşımı. Kısa tutuluyor: bu sorgu kayıt formunu bekletiyor ve çözülememesi
    /// zaten kabul edilebilir bir sonuç. Uzun beklemek, kullanıcıyı elle yazabileceği
    /// bir alan için bekletmek demek.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 4;

    /// <summary>Çözülen unvanların bellekte tutulma süresi (saat). Unvan sık değişen bir veri değil.</summary>
    public int CacheHours { get; set; } = 24;
}

/// <summary>
/// Bağlı sağlayıcı yokken kullanılan VKN sorgulama: her zaman "çözülemedi".
///
/// <para>Sahte bir unvan üretmiyor. Yanlış unvan, faturaya ve e-İrsaliyeye birebir
/// geçtiği için sessizce yanlış belge kesilmesine yol açardı; boş bırakıp kullanıcıya
/// yazdırmak her zaman daha güvenli.</para>
/// </summary>
public sealed class DisabledVknLookup : IVknLookup
{
    public string Name => "yok (elle giriş)";

    public bool IsLive => false;

    public Task<VknLookupResult> LookupAsync(string vkn, CancellationToken ct = default) =>
        Task.FromResult(VknLookupResult.NotFound("sağlayıcı bağlı değil"));
}

/// <summary>
/// GİB İnternet Vergi Dairesi üzerinden VKN → unvan çözümü.
///
/// <para><b>Durum — dikkat:</b> bu uç GİB tarafından belgelenmiş bir API değil, İVD
/// arayüzünün arka ucu. Habersiz değişebilir, hız sınırı uygulayabilir ya da erişimi
/// kesebilir. Bu yüzden: kısa zaman aşımı, sonuçların önbelleğe alınması ve her
/// başarısızlıkta sessizce elle girişe düşme. Kayıt akışı hiçbir koşulda buna bağlı
/// değil.</para>
///
/// <para>Sabit oturum anahtarı gerektirir; anahtarsız çalışmaz ve o durumda sınıf
/// hiç devreye alınmaz (bkz. <see cref="IsLive"/>).</para>
/// </summary>
public sealed class GibVknLookup(
    HttpClient httpClient,
    IMemoryCache cache,
    IOptions<VknLookupSettings> options,
    ILogger<GibVknLookup> logger) : IVknLookup
{
    private readonly VknLookupSettings _settings = options.Value;

    public string Name => "GİB İnternet Vergi Dairesi";

    public bool IsLive =>
        _settings.Enabled &&
        !string.IsNullOrWhiteSpace(_settings.SessionKey) &&
        !string.IsNullOrWhiteSpace(_settings.UserId);

    public async Task<VknLookupResult> LookupAsync(string vkn, CancellationToken ct = default)
    {
        if (!IsLive) return VknLookupResult.NotFound("sağlayıcı bağlı değil");

        var normalized = vkn?.Trim() ?? "";

        // Geçersiz numarayı dışarı sormanın anlamı yok; hem gereksiz istek hem de
        // sağlayıcı nezdinde gereksiz gürültü.
        if (!TurkishIdentifiers.IsValidVkn(normalized))
            return VknLookupResult.NotFound("geçersiz VKN");

        var cacheKey = $"vkn:{normalized}";
        if (cache.TryGetValue<VknLookupResult>(cacheKey, out var cached) && cached is not null)
            return cached;

        var result = await QueryAsync(normalized, ct);

        // Yalnızca çözülen sonuçlar uzun tutuluyor. Çözülemeyeni uzun süre saklamak,
        // geçici bir kesintiyi kalıcı bir "bu VKN yok" cevabına çevirirdi.
        cache.Set(cacheKey, result, result.Resolved
            ? TimeSpan.FromHours(_settings.CacheHours)
            : TimeSpan.FromMinutes(2));

        return result;
    }

    private async Task<VknLookupResult> QueryAsync(string vkn, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_settings.TimeoutSeconds));

        try
        {
            var token = await LoginAsync(timeout.Token);
            if (token is null) return VknLookupResult.NotFound("oturum açılamadı");

            using var response = await httpClient.PostAsync("/tvd_server/dispatch",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["cmd"] = "vergiNoIslemleri_vergiNumarasiSorgulama",
                    ["callid"] = Guid.CreateVersion7().ToString("N"),
                    ["pageName"] = "vergiNoIslemleri",
                    ["token"] = token,
                    ["jp"] = JsonSerializer.Serialize(new { vergiNo = vkn }),
                }), timeout.Token);

            if (!response.IsSuccessStatusCode)
                return VknLookupResult.NotFound($"HTTP {(int)response.StatusCode}");

            var payload = await response.Content.ReadFromJsonAsync<JsonElement>(timeout.Token);
            return Parse(payload);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Zaman aşımı: kullanıcı bekletilmez, elle girişe düşülür.
            logger.LogInformation("VKN sorgusu zaman aşımına uğradı ({Saniye}s).", _settings.TimeoutSeconds);
            return VknLookupResult.NotFound("zaman aşımı");
        }
        catch (Exception ex)
        {
            // Ağ hatası, beklenmedik gövde, şema değişikliği — hepsi aynı kapıya çıkar.
            // Kayıt akışı bundan etkilenmemeli, o yüzden hata yukarı taşınmıyor.
            logger.LogWarning(ex, "VKN sorgusu başarısız oldu.");
            return VknLookupResult.NotFound("servise ulaşılamadı");
        }
    }

    private async Task<string?> LoginAsync(CancellationToken ct)
    {
        using var response = await httpClient.PostAsync("/tvd_server/assos-login",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["assoscmd"] = "cfsession",
                ["rtype"] = "json",
                ["fskey"] = _settings.SessionKey!,
                ["fuserid"] = _settings.UserId!,
            }), ct);

        if (!response.IsSuccessStatusCode) return null;

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>(ct);

        return payload.TryGetProperty("token", out var token) && token.ValueKind == JsonValueKind.String
            ? token.GetString()
            : null;
    }

    /// <summary>
    /// Yanıttan unvanı çıkarır.
    ///
    /// <para>Alan adları belgelenmemiş ve zamanla değişebilir, bu yüzden birkaç olası
    /// ad deneniyor ve hiçbiri tutmazsa hata değil "çözülemedi" dönüyor: şema değişikliği
    /// kayıt akışını kırmamalı, yalnızca kolaylığı devre dışı bırakmalı.</para>
    /// </summary>
    private static VknLookupResult Parse(JsonElement payload)
    {
        if (payload.TryGetProperty("error", out var error) &&
            error.ValueKind is JsonValueKind.String && error.GetString() != "0")
            return VknLookupResult.NotFound("sağlayıcı hata döndürdü");

        var data = payload.TryGetProperty("data", out var d) ? d : payload;

        var title = FirstString(data, "unvan", "adSoyanUnvan", "adSoyadUnvan", "mukellefAdi", "title");
        if (string.IsNullOrWhiteSpace(title))
            return VknLookupResult.NotFound("yanıtta unvan yok");

        return VknLookupResult.Found(title, FirstString(data, "vergiDairesi", "vergiDairesiAdi"));
    }

    private static string? FirstString(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;

        foreach (var name in names)
            if (element.TryGetProperty(name, out var value) &&
                value.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(value.GetString()))
                return value.GetString();

        return null;
    }
}
