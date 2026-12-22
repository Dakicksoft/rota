using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Rota.ClientApp.Services.FleetOps;

public sealed record OrderDto(
    Guid Id, string PublicId, string Type, string Status,
    Guid? CustomerId, string? CustomerType, Guid? DriverAssignedId, Guid? VehicleAssignedId,
    bool Dispatched, DateTime? ScheduledAt, DateTime? Created)
{
    /// <summary>Sunucudan gelen Türkçe karşılık; boşsa ham koda düşülür.</summary>
    public string StatusLabel { get; init; } = "";
    public string TypeLabel { get; init; } = "";

    /// <summary>Müşteri adı; müşterisi olmayan siparişte boş.</summary>
    public string? CustomerName { get; init; }

    public string? PickupName { get; init; }
    public string? PickupCity { get; init; }
    public string? DropoffName { get; init; }
    public string? DropoffCity { get; init; }

    /// <summary>İnsanın okuyup söyleyebildiği takip numarası.</summary>
    public string? TrackingCode { get; init; }
}

/// <summary>Sipariş API'sinin ClientApp tarafı ("apiservice" HttpClient + cookie auth).</summary>
public sealed class OrderService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<OrderDto>?> GetOrdersAsync(int page = 1, int pageSize = 50, string? status = null, CancellationToken ct = default)
    {
        var url = $"/int/v1/orders?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(status) ? string.Empty : $"&status={Uri.EscapeDataString(status)}");
        return await Http.GetFromJsonAsync<PagedResult<OrderDto>>(url, ct);
    }

    /// <summary>Sipariş detayı: yük, koliler, duraklar ve takip geçmişi. Bulunamazsa null.</summary>
    public async Task<OrderDetailDto?> GetOrderAsync(Guid id, CancellationToken ct = default)
    {
        try
        {
            var response = await Http.GetAsync($"/int/v1/orders/{id}", ct);

            if (!response.IsSuccessStatusCode) return null;

            return await response.Content.ReadFromJsonAsync<OrderDetailDto>(ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Siparişi oluşturur: yük + koliler + duraklar + takip numarası tek çağrıda kurulur.
    ///
    /// <para>Hata metni sunucudan geliyor, uydurulmuyor: cari riski bloke olan müşteride
    /// gerekçe ("Sipariş alınamaz. …") tam olarak operatörün görmesi gereken cümledir ve
    /// yerine "kaydedilemedi" yazmak, onu var olmayan bir arızayı aramaya iterdi.</para>
    /// </summary>
    public async Task<(CreateOrderResultDto? Result, string? Error)> CreateOrderAsync(
        CreateOrderRequest request, CancellationToken ct = default)
    {
        HttpResponseMessage response;

        try
        {
            response = await Http.PostAsJsonAsync("/int/v1/orders", request, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return (null, "Sunucuya ulaşılamadı.");
        }

        if (response.IsSuccessStatusCode)
        {
            try
            {
                var result = await response.Content.ReadFromJsonAsync<CreateOrderResultDto>(ct);
                return result is null
                    ? (null, "Sipariş oluşturuldu ama yanıtı okunamadı; listeyi kontrol edin.")
                    : (result, null);
            }
            catch (JsonException)
            {
                return (null, "Sipariş oluşturuldu ama yanıtı okunamadı; listeyi kontrol edin.");
            }
        }

        if (response.StatusCode == HttpStatusCode.Forbidden)
            return (null, "Bu işlem için yetkiniz yok (sipariş oluşturma).");

        return (null, await ReadProblemAsync(response, ct) ?? "Sipariş oluşturulamadı.");
    }

    /// <summary>
    /// ProblemDetails gövdesinden gösterilecek mesajı çıkarır: önce alan-bazlı doğrulama
    /// hatası, sonra <c>detail</c>, sonra <c>title</c>. Gövde yoksa null.
    /// </summary>
    private static async Task<string?> ReadProblemAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            if (await response.Content.ReadFromJsonAsync<JsonElement?>(ct) is not { } body) return null;
            if (body.ValueKind != JsonValueKind.Object) return null;

            if (body.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                foreach (var property in errors.EnumerateObject())
                    if (property.Value.ValueKind == JsonValueKind.Array && property.Value.GetArrayLength() > 0)
                        return property.Value[0].GetString();

            if (body.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String)
                return detail.GetString();

            if (body.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String)
                return title.GetString();
        }
        catch (JsonException) { /* boş ya da JSON olmayan gövde */ }

        return null;
    }

    /// <summary>
    /// Siparişe sürücü/araç atar. Başarılıysa <c>null</c>, değilse gösterilecek mesaj döner.
    ///
    /// <para>403 ayrıca ele alınıyor: atama, sipariş görmekten ayrı bir izin
    /// (<c>FleetOpsAssignOrder</c>) ve yetkisi olmayan bir kullanıcıya "kaydedilemedi"
    /// demek, onu var olmayan bir arızayı aramaya iterdi.</para>
    ///
    /// <para><b>Boş değerler alanı kaldırıyor:</b> sunucu ikisini de olduğu gibi üzerine
    /// yazıyor, "yalnızca sürücüyü değiştir" diye bir çağrı yok.</para>
    /// </summary>
    public async Task<string?> AssignAsync(Guid orderId, Guid? driverId, Guid? vehicleId, CancellationToken ct = default)
    {
        HttpResponseMessage response;

        try
        {
            response = await Http.PostAsJsonAsync($"/int/v1/orders/{orderId}/assign", new { driverId, vehicleId }, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return "Sunucuya ulaşılamadı.";
        }

        if (response.IsSuccessStatusCode) return null;

        return response.StatusCode switch
        {
            HttpStatusCode.Forbidden => "Bu işlem için yetkiniz yok (sipariş atama).",
            HttpStatusCode.NotFound => "Sipariş bulunamadı; liste güncel olmayabilir.",
            _ => "Atama kaydedilemedi.",
        };
    }

    public async Task<bool> UpdateActivityAsync(Guid orderId, string activityCode, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/orders/{orderId}/activity", new { activityCode }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Siparişin teslim kanıtları; ulaşılamazsa null (boş listeden ayrı).</summary>
    public async Task<List<OrderProofDto>?> GetProofsAsync(Guid orderId, CancellationToken ct = default)
    {
        try
        {
            return await Http.GetFromJsonAsync<List<OrderProofDto>>(
                $"/int/v1/orders/{orderId}/proofs", ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Kanıt görüntüsünü gömülebilir bir <c>data:</c> adresine çevirir.
    ///
    /// <para><b>Neden bağlantı değil de gömme:</b> <c>&lt;img src&gt;</c> alt kaynak isteği ve
    /// tarayıcı ona oturumu her kurulumda taşımıyor; API ayrı kökteyse istek kimliksiz gidip
    /// kırık resim bırakırdı. Kanıt bir–iki küçük görüntü, bellekte taşınması sorun değil —
    /// kırık bir imza kutusu ise ekranı işe yaramaz kılar.</para>
    /// </summary>
    public async Task<string?> GetProofImageAsync(Guid orderId, Guid proofId, CancellationToken ct = default)
    {
        try
        {
            using var response = await Http.GetAsync(
                $"/int/v1/orders/{orderId}/proofs/{proofId}/file", ct);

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
}

/// <summary>Siparişin teslim kanıtı — sürücü uygulamasından yüklenen imza ya da fotoğraf.</summary>
public sealed record OrderProofDto(
    Guid Id, string PublicId, string Kind, string KindLabel,
    Guid? FileId, string? Remarks, DateTime? At);

// ── Sipariş detayı ───────────────────────────────────────────────────────────
// Sunucudaki OrderDetailDto'nun karşılığı. Etiketler (StatusLabel/TypeLabel) sunucuda
// üretiliyor: akış tanımı orada yaşıyor, kopyası burada tutulsa ikisi ayrışırdı.

public sealed record OrderPayloadDto(
    Guid Id, string PublicId, Guid? PickupId, Guid? DropoffId, Guid? ReturnId,
    string? Type, long? CodAmount, string? CodCurrency, string? PaymentMethod);

public sealed record OrderParcelDto(
    Guid Id, string PublicId, string Name, string? Type, double? Weight, string? WeightUnit,
    long? DeclaredValue, string? Currency, string? Sku, string? Barcode, Guid? DestinationId);

public sealed record OrderWaypointDto(
    Guid Id, string PublicId, Guid PlaceId, int Sequence, string? Type,
    DateTime? TimeWindowStart, DateTime? TimeWindowEnd, int? ServiceTime, bool PodRequired, string Status);

public sealed record OrderTrackingStatusDto(
    string Status, string Code, string? Details, bool Complete, DateTime? Created);

public sealed record OrderDetailDto(
    Guid Id, string PublicId, string Type, string Status,
    Guid? CustomerId, string? CustomerType, Guid? FacilitatorId, string? FacilitatorType,
    Guid? OrderConfigId, Guid? DriverAssignedId, Guid? VehicleAssignedId,
    bool Dispatched, DateTime? DispatchedAt, bool Started, DateTime? StartedAt,
    DateTime? ScheduledAt, bool PodRequired, string? PodMethod, string? Notes, DateTime? Created,
    string? TrackingCode,
    OrderPayloadDto? Payload,
    List<OrderParcelDto> Parcels,
    List<OrderWaypointDto> Waypoints,
    List<OrderTrackingStatusDto> TrackingHistory)
{
    /// <summary>Sunucudan gelen Türkçe karşılıklar; boşsa ham koda düşülür.</summary>
    public string StatusLabel { get; init; } = "";
    public string TypeLabel { get; init; } = "";
}

// ── Sipariş oluşturma ────────────────────────────────────────────────────────
// Sunucudaki CreateOrderCommand'ın gövdesi. Tutarlar kuruş, servis süresi saniye —
// ekran bunları kullanıcının birimlerinden (TL, dakika) çevirir.

public sealed record CreateOrderPayloadInput(
    Guid? PickupId, Guid? DropoffId, Guid? ReturnId, string? Type,
    long? CodAmount, string? CodCurrency, string? PaymentMethod);

public sealed record CreateOrderParcelInput(
    string Name, string? Type, string? Description, double? Weight, string? WeightUnit,
    double? Length, double? Width, double? Height, string? DimensionsUnit,
    long? DeclaredValue, string? Currency, string? Sku, string? Barcode, Guid? DestinationId);

public sealed record CreateOrderWaypointInput(
    Guid PlaceId, int Sequence, string? Type, DateTime? TimeWindowStart, DateTime? TimeWindowEnd,
    int? ServiceTime, bool PodRequired, string? PodMethod, string? Notes);

/// <summary><paramref name="Type"/> sunucudaki <c>OrderReferenceType</c> adıdır (ör. "CustomerOrder").</summary>
public sealed record CreateOrderReferenceInput(string Type, string Value, string? Source);

public sealed record CreateOrderRequest(
    string? Type, Guid? OrderConfigId, Guid? CustomerId, string? CustomerType,
    CreateOrderPayloadInput Payload,
    List<CreateOrderParcelInput>? Parcels,
    List<CreateOrderWaypointInput>? Waypoints,
    DateTime? ScheduledAt, bool PodRequired, string? PodMethod, string? Notes,
    List<CreateOrderReferenceInput>? References);

/// <summary>
/// <paramref name="CreditWarning"/> doluysa sipariş açıldı ama müşterinin cari riski
/// dikkat gerektiriyor; operatöre gösterilmeli. Blokajda sipariş hiç oluşmaz, hata döner.
/// </summary>
public sealed record CreateOrderResultDto(
    Guid Id, string PublicId, string TrackingCode, string? CreditDecision, string? CreditWarning);

// ── Harici referans ve numaradan arama ───────────────────────────────────────
public sealed record OrderReferenceDto(
    Guid Id, Guid OrderId, string Type, string TypeLabel, string Value, string? Source, DateTime? Created);

public sealed record OrderLookupResultDto(
    Guid OrderId, string PublicId, string Status, DateTime? ScheduledAt, DateTime? Created,
    string MatchedOn, string MatchedValue, string? TrackingCode)
{
    public string StatusLabel { get; init; } = "";
}

public sealed class OrderReferenceClientService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    /// <summary>
    /// Tek kutudan arama: harici referans, sipariş kodu, iç numara ve takip numarası
    /// birlikte taranır — operatör numaranın hangi sisteme ait olduğunu bilmez.
    /// </summary>
    public async Task<List<OrderLookupResultDto>?> LookupAsync(
        string reference, int limit = 20, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<OrderLookupResultDto>>(
            $"/int/v1/orders/lookup?reference={Uri.EscapeDataString(reference)}&limit={limit}", ct);

    public async Task<List<OrderReferenceDto>?> GetAsync(Guid orderId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<OrderReferenceDto>>(
            $"/int/v1/orders/{orderId}/references", ct);

    public async Task<bool> AddAsync(
        Guid orderId, string type, string value, string? source = null, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"/int/v1/orders/{orderId}/references",
            new { type, value, source }, ct)).IsSuccessStatusCode;

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/orders/references/{id}", ct)).IsSuccessStatusCode;
}
