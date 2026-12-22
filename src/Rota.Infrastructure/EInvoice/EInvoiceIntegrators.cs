using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;

namespace Rota.Infrastructure.EInvoice;

/// <summary>
/// Entegratör bağlı değilken kullanılan taşıma katmanı: belgeyi <b>hazırlanmış</b>
/// bırakır, dışarı hiçbir istek göndermez.
///
/// <para>Sahte bir "gönderildi" durumu üretmiyor. Gönderilmemiş faturayı gönderilmiş
/// göstermek, bu alandaki en tehlikeli sessiz hata olurdu: mükellef belgeyi kesilmiş
/// sanır, GİB'de kayıt yoktur ve fark ancak beyan döneminde ortaya çıkar.</para>
/// </summary>
public sealed class DisabledEInvoiceIntegrator(ILogger<DisabledEInvoiceIntegrator> logger)
    : IEInvoiceIntegrator
{
    public string Name => "yok (hazırlama modu)";

    public bool IsLive => false;

    public Task<EDocumentResponse> SendAsync(
        EDocumentEnvelope document, CancellationToken ct = default)
    {
        logger.LogInformation(
            "e-Belge gönderimi kapalı; {Kind} {Number} yalnızca hazırlandı.",
            document.Kind, document.Number);

        return Task.FromResult(EDocumentResponse.Prepared);
    }
}

/// <summary>
/// Jenerik REST entegratör adaptörü.
///
/// <para><b>Durum — dikkat:</b> bu adaptör belirli bir entegratörün sözleşmesine göre
/// yazılmadı; yaygın REST deseni varsayar (JSON gövde, base64 XML, Basic auth). Canlı
/// bir entegratör hesabıyla uçtan uca doğrulanmadı. Foriba/Logo/İzibiz gibi bir sağlayıcı
/// seçildiğinde bu sınıfın yerine o sağlayıcının sözleşmesine göre yazılmış bir
/// <see cref="IEInvoiceIntegrator"/> konmalıdır; port bunun için var.</para>
/// </summary>
public sealed class GenericRestEInvoiceIntegrator(
    HttpClient httpClient,
    IOptions<EInvoiceSettings> options,
    ILogger<GenericRestEInvoiceIntegrator> logger) : IEInvoiceIntegrator
{
    private readonly EInvoiceSettings _settings = options.Value;

    public string Name => "jenerik REST";

    public bool IsLive => _settings.Enabled && !string.IsNullOrWhiteSpace(_settings.BaseUrl);

    public async Task<EDocumentResponse> SendAsync(
        EDocumentEnvelope document, CancellationToken ct = default)
    {
        if (!IsLive) return EDocumentResponse.Prepared;

        var path = document.Kind == "despatch-advice" ? "/despatch-advices" : "/invoices";

        var payload = JsonSerializer.Serialize(new
        {
            scenario = document.Scenario,
            ettn = document.Ettn.ToString(),
            documentNumber = document.Number,
            xml = Convert.ToBase64String(Encoding.UTF8.GetBytes(document.Xml)),
            sandbox = _settings.Sandbox,
        });

        using var request = new HttpRequestMessage(
            HttpMethod.Post, _settings.BaseUrl.TrimEnd('/') + path)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };

        if (!string.IsNullOrWhiteSpace(_settings.Username))
            request.Headers.TryAddWithoutValidation("Authorization",
                "Basic " + Convert.ToBase64String(
                    Encoding.UTF8.GetBytes($"{_settings.Username}:{_settings.Password}")));

        try
        {
            using var response = await httpClient.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (response.IsSuccessStatusCode) return EDocumentResponse.Sent();

            logger.LogWarning(
                "e-Belge gönderimi başarısız: {Status} {Body}", response.StatusCode, body);

            return EDocumentResponse.Failed($"Entegratör hatası ({(int)response.StatusCode}).");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(ex, "e-Belge entegratör çağrısı başarısız");
            return EDocumentResponse.Failed("e-Belge entegratörüne ulaşılamadı.");
        }
    }
}
