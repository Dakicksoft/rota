using System.Net.Http.Json;

namespace Rota.PortalApp.Services;

/// <summary>
/// Sevkiyat satırı.
///
/// <para><c>StatusLabel</c> sunucudan geliyor: durum kodunun Türkçe karşılığı
/// <c>OrderFlow</c>'da tanımlı ve konsolla aynı kaynaktan okunmalı. İstemcide ikinci
/// bir sözlük tutmak, iki ekranın aynı duruma farklı ad vermesiyle biterdi.</para>
/// </summary>
public sealed record ShipmentDto(
    Guid Id, string PublicId, string Type, string Status,
    bool Dispatched, DateTime? ScheduledAt, DateTime? Created,
    string StatusLabel, string TypeLabel);

public sealed record PagedShipments(
    List<ShipmentDto> Items, int CurrentPage, int TotalItems, int TotalPages);

public sealed record StopDto(
    int Sequence, string? Type, string PlaceName, string? Address,
    DateTime? WindowStart, DateTime? WindowEnd, string Status, string StatusLabel, bool PodRequired);

public sealed record TrackingEventDto(string Status, string? Details, bool Complete, DateTime? At);

public sealed record ParcelDto(string Name, string? Type, double? Weight, string? WeightUnit);

public sealed record ShipmentDetailDto(
    Guid Id, string PublicId, string Type, string TypeLabel,
    string Status, string StatusLabel,
    DateTime? ScheduledAt, DateTime? Created, string? TrackingCode, string? Notes,
    bool PodRequired, bool HasProof,
    List<StopDto> Stops, List<ParcelDto> Parcels, List<TrackingEventDto> Timeline);

/// <summary>Sevkiyatın teslim kanıtı — sürücünün yüklediği imza ya da fotoğraf.</summary>
/// <param name="FileId">Görüntü dosyası; yalnızca not olarak kaydedilmiş kanıtta null.</param>
public sealed record ProofDto(
    Guid Id, string SubjectType, string KindLabel, Guid? FileId, string? Remarks, DateTime? At);

public sealed record InvoiceDto(
    Guid Id, string Number, DateOnly IssueDate, DateOnly? DueDate,
    long Total, long AmountPaid, long Balance, string Currency,
    string Status, string StatusLabel, bool Overdue);

/// <summary>İşlem sonucu. Hata mesajı sunucudan geliyor; istemci kendi cümlesini uydurmuyor.</summary>
public sealed record SaveResult(bool Ok, string? Error = null);

public sealed record ShipmentRequestDto(
    Guid Id, string PublicId, string Status, string StatusLabel,
    string PickupAddress, string DropoffAddress, string CargoDescription,
    DateTime? RequestedPickupAt, double? WeightKg, int? PieceCount,
    string? Notes, string? RejectionReason, Guid? OrderId, DateTime? Created);

public sealed record NewRequest(
    string PickupAddress, string DropoffAddress, string CargoDescription,
    string? PickupContact, string? DropoffContact, DateTime? RequestedPickupAt,
    double? WeightKg, int? PieceCount, string? Notes);

public sealed class ShipmentService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("portal");

    /// <summary>
    /// Müşterinin kendi sevkiyatları. Kimlik istekte taşınmıyor — sunucu oturumdan
    /// çözüyor, dolayısıyla başkasının sevkiyatları istenemiyor.
    /// </summary>
    public async Task<PagedShipments?> GetAsync(int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        try
        {
            return await Http.GetFromJsonAsync<PagedShipments>(
                $"/portal/v1/auth/shipments?page={page}&pageSize={pageSize}", ct);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<List<ShipmentRequestDto>?> GetRequestsAsync(CancellationToken ct = default)
    {
        try
        {
            return await Http.GetFromJsonAsync<List<ShipmentRequestDto>>("/portal/v1/auth/requests", ct);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    /// <summary>
    /// Talep gönderir. Doğrulama hatasında sunucunun mesajı dönüyor — hangi alanın
    /// kabul edilmediğini istemcide tahmin etmek yerine sunucuya sormak doğrusu.
    /// </summary>
    public async Task<SaveResult> CreateRequestAsync(NewRequest request, CancellationToken ct = default)
    {
        try
        {
            var response = await Http.PostAsJsonAsync("/portal/v1/auth/requests", request, ct);

            if (response.IsSuccessStatusCode) return new SaveResult(true);

            var problem = await response.Content.ReadAsStringAsync(ct);
            return new SaveResult(false, ExtractError(problem));
        }
        catch (HttpRequestException)
        {
            return new SaveResult(false, "Sunucuya ulaşılamadı. Bağlantınızı kontrol edip tekrar deneyin.");
        }
    }

    public async Task<bool> CancelRequestAsync(Guid id, CancellationToken ct = default)
    {
        try
        {
            var response = await Http.PostAsync($"/portal/v1/auth/requests/{id}/cancel", null, ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    /// <summary>
    /// Doğrulama yanıtından ilk anlamlı mesajı çıkarır. Ham JSON göstermek, kullanıcıya
    /// hangi alanı düzelteceğini söylemiyor.
    /// </summary>
    private static string ExtractError(string payload)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(payload);

            if (doc.RootElement.TryGetProperty("errors", out var errors))
                foreach (var field in errors.EnumerateObject())
                    foreach (var message in field.Value.EnumerateArray())
                        return message.GetString() ?? "";
        }
        catch
        {
            // Beklenmedik gövde: genel mesaja düşülüyor.
        }

        return "Talep gönderilemedi. Bilgileri kontrol edip tekrar deneyin.";
    }

    /// <summary>Müşterinin kendi faturaları. Taslaklar sunucuda süzülüyor.</summary>
    public async Task<List<InvoiceDto>?> GetInvoicesAsync(CancellationToken ct = default)
    {
        try
        {
            return await Http.GetFromJsonAsync<List<InvoiceDto>>("/portal/v1/auth/invoices", ct);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    /// <summary>
    /// Fatura PDF'inin indirme adresi.
    ///
    /// <para>Dosya doğrudan tarayıcıya indirtilmiyor: istek <c>Customer-Token</c> başlığı
    /// gerektiriyor ve düz bir bağlantı o başlığı taşıyamıyor. İçerik burada alınıp
    /// bellekten indiriliyor.</para>
    /// </summary>
    public async Task<byte[]?> GetInvoicePdfAsync(Guid id, CancellationToken ct = default)
    {
        try
        {
            var response = await Http.GetAsync($"/portal/v1/auth/invoices/{id}/pdf", ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct) : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    /// <summary>Sevkiyatın teslim kanıtları; ulaşılamazsa null (boş listeden ayrı).</summary>
    public async Task<List<ProofDto>?> GetProofsAsync(Guid shipmentId, CancellationToken ct = default)
    {
        try
        {
            return await Http.GetFromJsonAsync<List<ProofDto>>(
                $"/portal/v1/auth/shipments/{shipmentId}/proofs", ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Kanıt görüntüsünü gömülebilir bir <c>data:</c> adresine çevirir.
    ///
    /// <para>Fatura PDF'iyle aynı sebep: istek <c>Customer-Token</c> başlığı gerektiriyor ve
    /// düz bir <c>&lt;img src&gt;</c> o başlığı taşımıyor. İçerik burada alınıp gömülüyor.</para>
    /// </summary>
    public async Task<string?> GetProofImageAsync(Guid proofId, CancellationToken ct = default)
    {
        try
        {
            using var response = await Http.GetAsync($"/portal/v1/auth/proofs/{proofId}/download", ct);

            if (!response.IsSuccessStatusCode) return null;

            var type = response.Content.Headers.ContentType?.MediaType ?? "image/png";
            if (!type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;

            var bytes = await response.Content.ReadAsByteArrayAsync(ct);

            return $"data:{type};base64,{Convert.ToBase64String(bytes)}";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>Teslim kanıtı belgesi — konsolun ürettiğiyle aynı PDF.</summary>
    public async Task<byte[]?> GetProofsPdfAsync(Guid shipmentId, CancellationToken ct = default)
    {
        try
        {
            var response = await Http.GetAsync($"/portal/v1/auth/shipments/{shipmentId}/proofs/pdf", ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct) : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Tek sevkiyatın detayı. Başkasının sevkiyatı istenirse sunucu 404 dönüyor —
    /// "yetkiniz yok" demek, o sevkiyatın var olduğunu doğrulamak olurdu.
    /// </summary>
    public async Task<ShipmentDetailDto?> GetDetailAsync(Guid id, CancellationToken ct = default)
    {
        try
        {
            return await Http.GetFromJsonAsync<ShipmentDetailDto>(
                $"/portal/v1/auth/shipments/{id}", ct);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }
}
