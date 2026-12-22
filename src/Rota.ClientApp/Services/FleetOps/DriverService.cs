using System.Net;
using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

/// <summary>
/// Sunucunun döndürdüğü alanların bir bölümü. Yeni alanlar sona ekleniyor: kayıt konumsal
/// olduğu için araya eklemek, DTO'yu elle kuran her yeri sessizce kaydırırdı.
/// </summary>
/// <param name="LocationUpdatedAt">
/// Son konum bildiriminin zamanı. Canlı harita bunu bayatlık göstergesi için kullanıyor:
/// bu alan olmadan üç gün önce bildirim yapmış bir sürücü, haritada az önce bildirmiş gibi
/// görünüyordu.
///
/// <para><b>UTC ama soneksiz geliyor.</b> Sütun <c>timestamp without time zone</c> ve Npgsql'in
/// eski davranışı açık; değer UTC olduğu hâlde JSON'a <c>Z</c> olmadan çıkıyor. Tarayıcıya
/// olduğu gibi verilirse yerel saat sayılıyor: UTC+3'te her konum üç saat yaşlanıyor ve bütün
/// marker'lar kalıcı olarak bayat görünüyor. Dönüşüm <c>opsmap.js</c> içindeki
/// <c>parseUtc</c>'de.</para>
/// </param>
public sealed record DriverDto(
    Guid Id, string PublicId, string Name, string? Phone, string? Email,
    string Status, bool Online, double? Longitude, double? Latitude, DateTime? Created,
    string? DriversLicenseNumber = null, Guid? VehicleId = null, Guid? VendorId = null,
    bool HasAccount = false, DateTime? LocationUpdatedAt = null, DateTime? LastSeenAt = null)
{
    public string StatusLabel { get; init; } = "";

    /// <summary>Pasif sürücüye görev verilmez; ekranda ayrı gösterilir.</summary>
    public bool IsInactive => string.Equals(Status, "inactive", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Konum izinin tek noktası; eskiden yeniye sıralı gelir.</summary>
public sealed record TrackPointDto(
    double Longitude, double Latitude, DateTime RecordedAt, double? Speed, double? Heading);

/// <summary>
/// Üretilen giriş bilgisi. <see cref="Password"/> sunucuda saklanmıyor — ekranda bir kez
/// gösterilir, kapanınca yalnızca yeniden sıfırlayarak öğrenilebilir.
/// </summary>
public sealed record DriverCredentialResult(
    bool Succeeded, string? Error = null, string? Email = null, string? Password = null);

/// <summary>Sürücü API'sinin ClientApp tarafı.</summary>
public sealed class DriverService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<DriverDto>?> GetDriversAsync(int page = 1, int pageSize = 50, string? status = null, CancellationToken ct = default)
    {
        var url = $"/int/v1/drivers?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(status) ? string.Empty : $"&status={Uri.EscapeDataString(status)}");
        return await Http.GetFromJsonAsync<PagedResult<DriverDto>>(url, ct);
    }

    /// <summary>Sürücünün son <paramref name="hours"/> saatlik konum izi (canlı haritadaki rota).</summary>
    public async Task<IReadOnlyList<TrackPointDto>?> GetDriverTrackAsync(
        Guid id, int hours = 4, int limit = 500, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<IReadOnlyList<TrackPointDto>>(
            $"/int/v1/drivers/{id}/track?hours={hours}&limit={limit}", ct);

    public async Task<bool> CreateDriverAsync(
        string name, string? phone, string? email = null, string? driversLicenseNumber = null,
        CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            "/int/v1/drivers", new { name, phone, email, driversLicenseNumber }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateDriverAsync(
        Guid id, string name, string? phone, string? email, string? driversLicenseNumber,
        Guid? vehicleId = null, Guid? vendorId = null, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/drivers/{id}",
            new { name, phone, email, driversLicenseNumber, vehicleId, vendorId }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Pasife alma/geri alma — <c>inactive</c> ve <c>available</c>.</summary>
    public async Task<bool> SetStatusAsync(Guid id, string status, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/drivers/{id}/status", new { status }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>
    /// Siler. Geçmişi olan sürücüde sunucu 409 ve bir açıklama döndürüyor; mesaj olduğu gibi
    /// taşınıyor çünkü hangi kayıtların engellediğini yalnızca sunucu biliyor.
    /// </summary>
    public async Task<(bool Ok, string? Error)> DeleteDriverAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.DeleteAsync($"/int/v1/drivers/{id}", ct);

        if (response.IsSuccessStatusCode) return (true, null);

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            var problem = await response.Content.ReadFromJsonAsync<ErrorBody>(ct);
            return (false, problem?.Error ?? "Sürücü silinemedi.");
        }

        return (false, response.StatusCode == HttpStatusCode.NotFound
            ? "Sürücü bulunamadı."
            : "Sürücü silinemedi.");
    }

    // ── Mobil giriş hesabı ──────────────────────────────────────────────────

    /// <summary>Sürücüye mobil uygulama hesabı açar; üretilen geçici parola döner.</summary>
    public async Task<DriverCredentialResult> CreateAccountAsync(Guid id, CancellationToken ct = default) =>
        await ReadCredentialAsync(await Http.PostAsync($"/int/v1/drivers/{id}/account", null, ct), ct);

    /// <summary>Yeni geçici parola üretir; sürücü yeniden ilk giriş akışına düşer.</summary>
    public async Task<DriverCredentialResult> ResetAccountPasswordAsync(Guid id, CancellationToken ct = default) =>
        await ReadCredentialAsync(
            await Http.PostAsync($"/int/v1/drivers/{id}/account/reset-password", null, ct), ct);

    /// <summary>
    /// Sunucunun gerekçesi olduğu gibi taşınıyor: e-posta eksik mi, adres başkasında mı
    /// kullanılıyor — kullanıcının ne yapacağını yalnızca o metin söylüyor.
    /// </summary>
    private static async Task<DriverCredentialResult> ReadCredentialAsync(
        HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            var ok = await response.Content.ReadFromJsonAsync<CredentialBody>(ct);
            return new DriverCredentialResult(true, null, ok?.Email, ok?.Password);
        }

        var error = await response.Content.ReadFromJsonAsync<ErrorBody>(ct);
        return new DriverCredentialResult(false, error?.Error ?? "İşlem tamamlanamadı.");
    }

    private sealed record CredentialBody(string? Email, string? Password);

    private sealed record ErrorBody(string? Error);
}
