using System.Net;
using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

public sealed record CompanySettingsDto(
    Guid Id, string Name, string? TaxNumber, string PublicId,
    string Country, string Currency, string Timezone, string? PortalKey, string? PortalHost);

public sealed record UpdateCompanySettingsRequest(string Name, string TaxNumber, string Timezone);

/// <summary>Kaydetme sonucu. Hata mesajı sunucudan geliyor; istemci kendi cümlesini uydurmuyor.</summary>
public sealed record SaveResult(bool Ok, string? Error = null);

public sealed class CompanySettingsService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<CompanySettingsDto?> GetAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<CompanySettingsDto>("/int/v1/company/settings", ct);

    public async Task<SaveResult> UpdateAsync(UpdateCompanySettingsRequest request, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync("/int/v1/company/settings", request, ct);

        if (response.IsSuccessStatusCode) return new SaveResult(true);

        // 403: izin yok — sahip olmayan biri kaydetmeye çalıştı.
        if (response.StatusCode == HttpStatusCode.Forbidden)
            return new SaveResult(false, "Bu ayarları yalnızca şirket sahibi değiştirebilir.");

        // 422: sunucu neden kabul etmediğini açıklıyor (geçersiz VKN, başkasına ait
        // numara, tanınmayan saat dilimi). O metni gizleyip kendi cümlemizi yazmak,
        // kullanıcıyı hangi alanı düzelteceğini bilmeden bırakırdı.
        if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
        {
            try
            {
                var problem = await response.Content.ReadFromJsonAsync<ErrorPayload>(ct);
                if (!string.IsNullOrWhiteSpace(problem?.Error))
                    return new SaveResult(false, problem.Error);
            }
            catch
            {
                // Gövde okunamadıysa genel mesaja düşülüyor.
            }
        }

        return new SaveResult(false, "Ayarlar kaydedilemedi. Bilgileri kontrol edip tekrar deneyin.");
    }

    /// <summary>Portal anahtarını üretir/yeniler ve yeni değeri döner.</summary>
    public async Task<string?> RegeneratePortalKeyAsync(CancellationToken ct = default)
    {
        var response = await Http.PostAsync("/int/v1/company/portal-key", null, ct);

        if (!response.IsSuccessStatusCode) return null;

        var payload = await response.Content.ReadFromJsonAsync<KeyPayload>(ct);
        return payload?.Key;
    }

    /// <summary>
    /// Portal alan adını belirler; null ya da boş gönderilirse kaldırılır. Hata metnini
    /// sunucudan olduğu gibi taşıyor: "bu ad alınmış" ile "biçim yanlış" farklı şeyler.
    /// </summary>
    public async Task<string?> SetPortalHostAsync(string? host, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync("/int/v1/company/portal-host", new { host }, ct);

        if (response.IsSuccessStatusCode) return null;

        try
        {
            var payload = await response.Content.ReadFromJsonAsync<ErrorPayload>(ct);
            return string.IsNullOrWhiteSpace(payload?.Error) ? "Alan adı kaydedilemedi." : payload.Error;
        }
        catch
        {
            return "Alan adı kaydedilemedi.";
        }
    }

    private sealed record KeyPayload(string? Key);

    private sealed record ErrorPayload(string? Error);
}
