using System.Net;
using System.Net.Http.Json;

namespace Rota.StoreApp.Services;

public sealed record AddressSuggestionDto(
    string DisplayName, double Longitude, double Latitude,
    string? Street, string? Neighborhood, string? District,
    string? City, string? Province, string? PostalCode);

public sealed record DeliveryAddressResult(Guid PlaceId, string PublicId, string DisplayName);

/// <summary>Teklifin tek kalemi — sunucu sözleşmesi: kod, açıklama, tutar, para birimi.</summary>
public sealed record QuoteLine(string Code, string? Details, long Amount, string Currency);

public sealed record CartQuoteResult(
    long Subtotal, long DeliveryFee, long Total, string Currency,
    double DistanceMeters, Guid ServiceRateId, List<QuoteLine> DeliveryLines);

public sealed record GatewayDto(
    Guid Id, string PublicId, Guid StoreId, string Name, string? Description, string Code,
    string Type, bool Sandbox, bool IsActive, bool HasConfig);

public sealed record CheckoutSessionResult(
    bool Success, Guid? CheckoutId, string? Token,
    long Subtotal, long DeliveryFee, long Tip, long Total, string Currency,
    bool RequiresPayment, string? RedirectUrl, string? HtmlContent, string? ErrorMessage);

public sealed record CaptureCheckoutResult(
    bool Success, Guid? OrderId, string? OrderPublicId, string? TrackingCode, string? ErrorMessage);

public sealed record TrackingStatusDto(
    string Status, string Code, string? Details, bool Complete,
    double? Longitude, double? Latitude, DateTime? At);

public sealed record OrderTrackingDto(
    string TrackingNumber, Guid OwnerId, string OwnerType, List<TrackingStatusDto> History);

public sealed record MyOrderDto(
    Guid Id, string PublicId, string Type, string Status, string StatusLabel, string TypeLabel,
    bool Dispatched, DateTime? ScheduledAt, DateTime? Created);

public sealed record PagedOrders(
    List<MyOrderDto> Items, int CurrentPage, int TotalItems, int TotalPages);

/// <summary>
/// Bir çağrının neden başarısız olduğu.
///
/// <para>Ayrım gerekiyor: "sunucuya ulaşılamadı" ile "oturumunuz bitti" kullanıcıdan
/// bambaşka şeyler istiyor. İkisini aynı mesajla göstermek, oturumu düşmüş kullanıcıyı
/// internet bağlantısını kontrol etmeye yönlendiriyordu.</para>
/// </summary>
public enum FetchFailure { None, Offline, Unauthorized, Other }

public sealed record FetchResult<T>(T? Data, FetchFailure Failure)
{
    public bool Ok => Failure == FetchFailure.None;
}

/// <summary>
/// Ödeme akışının ve sipariş kayıtlarının çağrıları: adres → teklif → oturum →
/// yakalama, ardından takip ve geçmiş.
///
/// <para>Tutarların hiçbiri burada hesaplanmıyor. Ara toplam, teslimat ücreti ve genel
/// toplam her adımda sunucudan geliyor — istemcide hesaplanan bir fiyat, ödeme anında
/// sunucununkiyle uyuşmadığında müşteri ekranda gördüğünden farklı bir tutar öder.</para>
/// </summary>
public sealed class CheckoutService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("store");

    // ── Adres ───────────────────────────────────────────────────────────────

    public async Task<List<AddressSuggestionDto>> SearchAddressAsync(string query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 3) return [];

        try
        {
            var path = $"/storefront/v1/addresses/search?q={Uri.EscapeDataString(query.Trim())}&limit=6";
            return await Http.GetFromJsonAsync<List<AddressSuggestionDto>>(path, ct) ?? [];
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            // Adres sağlayıcısı yavaş ya da ulaşılamaz olabiliyor. Boş liste dönmek,
            // kullanıcının adresi elle tamamlamasına izin veriyor; hata ekranı akışı
            // tamamen durdururdu.
            return [];
        }
    }

    public async Task<DeliveryAddressResult?> SaveAddressAsync(object body, CancellationToken ct = default) =>
        await PostAsync<DeliveryAddressResult>("/storefront/v1/addresses", body, ct);

    // ── Teklif ──────────────────────────────────────────────────────────────

    /// <summary>Teslimat ücreti teklifi. Adres seçilmeden çağrılamaz.</summary>
    public async Task<CartQuoteResult?> GetQuoteAsync(Guid cartId, Guid dropoffPlaceId, CancellationToken ct = default)
    {
        try
        {
            return await Http.GetFromJsonAsync<CartQuoteResult>(
                $"/storefront/v1/carts/{cartId}/quote?dropoffPlaceId={dropoffPlaceId}", ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    // ── Ödeme ───────────────────────────────────────────────────────────────

    public async Task<List<GatewayDto>> GetGatewaysAsync(CancellationToken ct = default)
    {
        try
        {
            return await Http.GetFromJsonAsync<List<GatewayDto>>("/storefront/v1/gateways", ct) ?? [];
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return [];
        }
    }

    /// <summary>
    /// Ödeme oturumunu açar. Başarısızlıkta sunucunun gerekçesi korunuyor: "sepet boş",
    /// "adres zorunlu" gibi mesajlar kullanıcının düzeltebileceği şeyler.
    /// </summary>
    public async Task<CheckoutSessionResult> BeginAsync(object body, CancellationToken ct = default)
    {
        var result = await PostAllowingFailureAsync<CheckoutSessionResult>("/storefront/v1/checkouts/before", body, ct);
        return result ?? new CheckoutSessionResult(
            false, null, null, 0, 0, 0, 0, "TRY", false, null, null,
            "Ödeme başlatılamadı. Bağlantınızı kontrol edip tekrar deneyin.");
    }

    public async Task<CaptureCheckoutResult> CaptureAsync(string token, CancellationToken ct = default)
    {
        var result = await PostAllowingFailureAsync<CaptureCheckoutResult>(
            "/storefront/v1/checkouts/capture", new { token }, ct);

        return result ?? new CaptureCheckoutResult(
            false, null, null, null,
            "Sipariş oluşturulamadı. Tutar tahsil edildiyse mağazayla iletişime geçin.");
    }

    /// <summary>Takip numarasıyla sipariş geçmişi. Giriş gerektirmiyor: numarayı bilen görür.</summary>
    public async Task<OrderTrackingDto?> GetTrackingAsync(string code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;

        try
        {
            return await Http.GetFromJsonAsync<OrderTrackingDto>(
                $"/storefront/v1/track/{Uri.EscapeDataString(code)}", ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    // ── Sipariş kayıtları ───────────────────────────────────────────────────

    /// <summary>
    /// Giriş yapmış müşterinin kendi siparişleri. Jetonu HTTP işleyicisi ekliyor;
    /// sunucu da müşteriyi jetondan çözüyor — istemci "kimin siparişleri" diye
    /// bir parametre göndermiyor, gönderebilseydi başkasınınkini isteyebilirdi.
    /// </summary>
    public async Task<FetchResult<PagedOrders>> GetMyOrdersAsync(int page = 1, CancellationToken ct = default)
    {
        HttpResponseMessage response;

        try
        {
            // GetFromJsonAsync kullanılmıyor: 2xx dışında HttpRequestException fırlatıyor
            // ve durum kodu kayboluyor. O yüzden 401 de "sunucuya ulaşılamadı" görünüyordu.
            response = await Http.GetAsync($"/storefront/v1/auth/orders?page={page}&pageSize=20", ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return new FetchResult<PagedOrders>(null, FetchFailure.Offline);
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return new FetchResult<PagedOrders>(null, FetchFailure.Unauthorized);

        if (!response.IsSuccessStatusCode)
            return new FetchResult<PagedOrders>(null, FetchFailure.Other);

        var data = await ReadAsync<PagedOrders>(response, ct);

        return data is null
            ? new FetchResult<PagedOrders>(null, FetchFailure.Other)
            : new FetchResult<PagedOrders>(data, FetchFailure.None);
    }

    // ── Ortak ───────────────────────────────────────────────────────────────

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        try { return await response.Content.ReadFromJsonAsync<T>(ct); }
        catch (Exception e) when (e is System.Text.Json.JsonException or NotSupportedException) { return default; }
    }

    private async Task<T?> PostAsync<T>(string path, object body, CancellationToken ct)
    {
        try
        {
            var response = await Http.PostAsJsonAsync(path, body, ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<T>(ct) : default;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return default;
        }
    }

    /// <summary>
    /// Başarısız yanıtın gövdesini de okur. Ödeme uçları hatayı 422 ile ve gerekçesiyle
    /// döndürüyor; gövdeyi atıp genel bir mesaj göstermek, kullanıcıdan düzeltebileceği
    /// bilgiyi saklamak olurdu.
    /// </summary>
    private async Task<T?> PostAllowingFailureAsync<T>(string path, object body, CancellationToken ct)
    {
        try
        {
            var response = await Http.PostAsJsonAsync(path, body, ct);
            return await response.Content.ReadFromJsonAsync<T>(ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or NotSupportedException
                                     or System.Text.Json.JsonException)
        {
            return default;
        }
    }
}
