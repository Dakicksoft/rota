using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Kişiler ──────────────────────────────────────────────────────────────────
public sealed record ContactDto(
    Guid Id, string PublicId, string Name, string? Title, string? Email, string? Phone, string Type, string Status, DateTime? Created)
{
    public string TypeLabel { get; init; } = "";
}

public sealed class ContactService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<ContactDto>?> GetContactsAsync(int page = 1, int pageSize = 50, string? type = null, string? search = null, CancellationToken ct = default)
    {
        var url = $"/int/v1/contacts?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(type) ? "" : $"&type={Uri.EscapeDataString(type)}")
                  + (string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}");
        return await Http.GetFromJsonAsync<PagedResult<ContactDto>>(url, ct);
    }

    /// <summary>Tek kişi — siparişin müşterisini kimlikten ada çevirmek için. Bulunamazsa null.</summary>
    public async Task<ContactDto?> GetContactAsync(Guid id, CancellationToken ct = default)
    {
        try
        {
            var response = await Http.GetAsync($"/int/v1/contacts/{id}", ct);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<ContactDto>(ct)
                : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    public async Task<bool> CreateContactAsync(string name, string? type, string? email, string? phone, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/contacts", new { name, type, email, phone }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateContactAsync(
        Guid id, string name, string? title, string? email, string? phone, string? notes = null,
        CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/contacts/{id}", new { name, title, email, phone, notes }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Kişinin kendi durumu — vitrin hesabından ayrı. <c>active</c> / <c>inactive</c>.</summary>
    public async Task<bool> SetContactStatusAsync(Guid id, string status, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/contacts/{id}/status", new { status }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Ticari geçmişi olan kişide 409; mesajı sunucu üretiyor.</summary>
    public async Task<(bool Ok, string? Error)> DeleteContactAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.DeleteAsync($"/int/v1/contacts/{id}", ct);

        if (response.IsSuccessStatusCode) return (true, null);

        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
            return (false, problem?.GetValueOrDefault("error") ?? "Kişi silinemedi.");
        }

        return (false, "Kişi silinemedi.");
    }

    // ── Storefront giriş hesabı ──────────────────────────────────────────────
    // Parola yalnızca oluşturma/sıfırlama yanıtında bir kez döner — saklanmaz, tekrar okunamaz.

    public async Task<CustomerAccountStatusDto?> GetAccountAsync(Guid contactId, CancellationToken ct = default)
    {
        var response = await Http.GetAsync($"/int/v1/contacts/{contactId}/account", ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<CustomerAccountStatusDto>(ct)
            : null;
    }

    public async Task<CustomerCredentialResult> CreateAccountAsync(
        Guid contactId, string? email = null, string? password = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            $"/int/v1/contacts/{contactId}/account", new { email, password }, ct);

        return await ReadCredentialAsync(response, ct);
    }

    public async Task<CustomerCredentialResult> ResetAccountPasswordAsync(
        Guid accountId, string? password = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            $"/int/v1/contacts/accounts/{accountId}/reset-password", new { password }, ct);

        return await ReadCredentialAsync(response, ct);
    }

    public async Task<bool> SetAccountActiveAsync(Guid accountId, bool isActive, CancellationToken ct = default)
    {
        var response = await Http.PutAsync(
            $"/int/v1/contacts/accounts/{accountId}/active?isActive={(isActive ? "true" : "false")}", null, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UnlockAccountAsync(Guid accountId, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/contacts/accounts/{accountId}/unlock", null, ct)).IsSuccessStatusCode;

    public async Task<int> RevokeAccountSessionsAsync(Guid accountId, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/contacts/accounts/{accountId}/revoke-sessions", null, ct);
        if (!response.IsSuccessStatusCode) return 0;

        var body = await response.Content.ReadFromJsonAsync<RevokedResult>(ct);
        return body?.Revoked ?? 0;
    }

    private static async Task<CustomerCredentialResult> ReadCredentialAsync(
        HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            var ok = await response.Content.ReadFromJsonAsync<CredentialPayload>(ct);
            return new CustomerCredentialResult(true, null, ok?.Email, ok?.Password);
        }

        var error = await response.Content.ReadFromJsonAsync<ErrorPayload>(ct);
        return new CustomerCredentialResult(false, error?.Error ?? "İşlem tamamlanamadı.");
    }

    private sealed record CredentialPayload(Guid? AccountId, string? Email, string? Password);
    private sealed record ErrorPayload(string? Error);
    private sealed record RevokedResult(int Revoked);
}

/// <summary>Müşterinin vitrin giriş hesabının durumu (parola içermez).</summary>
public sealed record CustomerAccountStatusDto(
    Guid Id, Guid ContactId, string Email, bool IsActive, bool EmailVerified,
    DateTime? LastLoginAt, DateTime? LockedUntil, int ActiveSessions);

/// <summary>Hesap açma/parola sıfırlama sonucu — parola yalnızca burada görünür.</summary>
public sealed record CustomerCredentialResult(
    bool Succeeded, string? Error = null, string? Email = null, string? Password = null);

// ── Tedarikçiler ─────────────────────────────────────────────────────────────
public sealed record VendorDto(
    Guid Id, string PublicId, string Name, string? Type, string Status, string? Email, string? Phone, string? BusinessId, DateTime? Created);

public sealed class VendorService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<VendorDto>?> GetVendorsAsync(int page = 1, int pageSize = 50, string? search = null, CancellationToken ct = default)
    {
        var url = $"/int/v1/vendors?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}");
        return await Http.GetFromJsonAsync<PagedResult<VendorDto>>(url, ct);
    }

    public async Task<bool> CreateVendorAsync(string name, string? email, string? phone, string? businessId, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/vendors", new { name, email, phone, businessId }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateVendorAsync(
        Guid id, string name, string? type, string? email, string? phone, string? businessId,
        CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/vendors/{id}", new { name, type, email, phone, businessId }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> SetVendorStatusAsync(Guid id, string status, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/vendors/{id}/status", new { status }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Ticari geçmişi olan tedarikçide 409; mesajı sunucu üretiyor.</summary>
    public async Task<(bool Ok, string? Error)> DeleteVendorAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.DeleteAsync($"/int/v1/vendors/{id}", ct);

        if (response.IsSuccessStatusCode) return (true, null);

        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
            return (false, problem?.GetValueOrDefault("error") ?? "Tedarikçi silinemedi.");
        }

        return (false, "Tedarikçi silinemedi.");
    }
}

// ── Adresler ─────────────────────────────────────────────────────────────────
public sealed record PlaceDto(
    Guid Id, string PublicId, string Name, string? City, string? District, string? Province,
    double? Longitude, double? Latitude, DateTime? Created);

public sealed class PlaceService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    /// <summary>Kayıtlı adresleri sayfa sayfa getirir.</summary>
    /// <param name="search">
    /// Ad ya da şehirde geçen metin. Sipariş ekranındaki adres kutusu bunu kullanıyor:
    /// adres sayısı sayfa boyutunu aştığında sunucuda süzmek, ilk 50 kaydı çekip
    /// tarayıcıda aramaktan farklı bir şey — ikincisi listedeki adresi "yok" gösterirdi.
    /// </param>
    public async Task<PagedResult<PlaceDto>?> GetPlacesAsync(
        int page = 1, int pageSize = 50, string? search = null, CancellationToken ct = default)
    {
        var url = $"/int/v1/places?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}");
        return await Http.GetFromJsonAsync<PagedResult<PlaceDto>>(url, ct);
    }

    /// <summary>Tek adres — durak listesinde kimlikten ada çevirmek için. Bulunamazsa null.</summary>
    public async Task<PlaceDto?> GetPlaceAsync(Guid id, CancellationToken ct = default)
    {
        try
        {
            var response = await Http.GetAsync($"/int/v1/places/{id}", ct);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<PlaceDto>(ct)
                : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    public async Task<bool> UpdatePlaceAsync(
        Guid id, string name, string? city, string? district, string? province,
        double? longitude = null, double? latitude = null, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/places/{id}",
            new { name, city, district, province, longitude, latitude }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Kullanımdaki adreste 409; mesajı sunucu üretiyor.</summary>
    public async Task<(bool Ok, string? Error)> DeletePlaceAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.DeleteAsync($"/int/v1/places/{id}", ct);

        if (response.IsSuccessStatusCode) return (true, null);

        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
            return (false, problem?.GetValueOrDefault("error") ?? "Adres silinemedi.");
        }

        return (false, "Adres silinemedi.");
    }

    public async Task<bool> CreatePlaceAsync(string name, string? city, string? district, string? province, double? longitude, double? latitude, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/places", new { name, city, district, province, longitude, latitude }, ct);
        return response.IsSuccessStatusCode;
    }
}

// ── Filolar ──────────────────────────────────────────────────────────────────
public sealed record FleetDto(
    Guid Id, string PublicId, string Name, string? Task, string Status, string? Color, DateTime? Created)
{
    public string StatusLabel { get; init; } = "";
}

public sealed class FleetService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<FleetDto>?> GetFleetsAsync(int page = 1, int pageSize = 50, string? search = null, CancellationToken ct = default)
    {
        var url = $"/int/v1/fleets?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}");
        return await Http.GetFromJsonAsync<PagedResult<FleetDto>>(url, ct);
    }

    public async Task<bool> CreateFleetAsync(string name, string? task, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/fleets", new { name, task }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateFleetAsync(
        Guid id, string name, string? task, string? color = null, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync($"/int/v1/fleets/{id}", new { name, task, color }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Pasife alma/geri açma — <c>active</c> ve <c>inactive</c>.</summary>
    public async Task<bool> SetFleetStatusAsync(Guid id, string status, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/fleets/{id}/status", new { status }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Alt filosu olan filo 409 döner; mesaj sunucudan geliyor.</summary>
    public async Task<(bool Ok, string? Error)> DeleteFleetAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.DeleteAsync($"/int/v1/fleets/{id}", ct);

        if (response.IsSuccessStatusCode) return (true, null);

        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
            return (false, problem?.GetValueOrDefault("error") ?? "Filo silinemedi.");
        }

        return (false, "Filo silinemedi.");
    }
}
