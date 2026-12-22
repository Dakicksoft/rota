using System.Net.Http.Json;

namespace Rota.ClientApp.Services.Identity;

/// <summary>VKN sorgusu yanıtı. Çözülemediğinde <c>Resolved=false</c>, unvan null.</summary>
public sealed record VknLookupResponse(bool Resolved, string? Title);

/// <summary>
/// Kayıt formundaki VKN → unvan kolaylığı.
///
/// <para>Üretilen API istemcisi yerine düz <c>HttpClient</c>: tek uç için Kiota
/// üretici sınıfı elle yazmak, kazandığından çok bakım maliyeti getirirdi.</para>
///
/// <para>Hiçbir koşulda hata fırlatmaz. Bu servis bir kolaylık; çalışmadığında
/// kullanıcı unvanı elle yazıyor ve kayıt akışı hiç etkilenmiyor.</para>
/// </summary>
public sealed class VknLookupService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<VknLookupResponse> LookupAsync(string vkn, CancellationToken ct = default)
    {
        try
        {
            var response = await Http.GetFromJsonAsync<VknLookupResponse>(
                $"/account/vkn-lookup?vkn={Uri.EscapeDataString(vkn)}", ct);

            return response ?? new VknLookupResponse(false, null);
        }
        catch
        {
            return new VknLookupResponse(false, null);
        }
    }
}
