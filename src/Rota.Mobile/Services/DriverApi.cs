using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Rota.Mobile.Services;

/// <summary>
/// Sürücü uçlarının istemcisi (<c>/driver/v1</c>).
///
/// <para>Her istek jetonu <see cref="DriverSession"/>'dan alıyor; jeton süresi dolmuşsa
/// orada sessizce yenileniyor. Sürücü kimliği hiçbir çağrıda parametre olarak gitmiyor —
/// sunucu onu jetondan çözüyor. Gönderilebilseydi başkasının işleri istenebilirdi.</para>
///
/// <para>Ağ hataları istisna olarak dışarı çıkmıyor: sürücü tünelde, bodrumda ve kapsama
/// dışında çalışıyor ve uygulama her seferinde çökmemeli. Çağrılar ya sonucu ya da
/// gösterilecek bir hata metni döndürüyor.</para>
/// </summary>
public sealed class DriverApi
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _factory;
    private readonly DriverSession _session;

    public DriverApi(IHttpClientFactory factory, DriverSession session)
    {
        _factory = factory;
        _session = session;
    }

    private HttpClient Http => _factory.CreateClient("rota");

    // ── Görevler ────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<DriverTask>?> GetTasksAsync(
        bool includeFinished = false, CancellationToken ct = default)
    {
        var response = await SendAsync(HttpMethod.Get, $"/driver/v1/tasks?includeFinished={includeFinished}", null, ct);

        if (response is null || !response.IsSuccessStatusCode) return null;

        return await ReadAsync<List<DriverTask>>(response, ct);
    }

    /// <summary>
    /// Sürücünün güncel seferi (alım durakları dâhil sıralı rota). Sefer yoksa sunucu 204
    /// döndürür ve burada <c>null</c> olur — bu bir hata değil, "sefere bağlı değilsin" demek.
    /// </summary>
    public async Task<DriverManifest?> GetManifestAsync(CancellationToken ct = default)
    {
        var response = await SendAsync(HttpMethod.Get, "/driver/v1/manifest", null, ct);

        if (response is null || !response.IsSuccessStatusCode) return null;
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent) return null;

        return await ReadAsync<DriverManifest>(response, ct);
    }

    /// <summary>
    /// İşi bir sonraki adıma taşır. Teslim kanıtı ve konum aynı çağrıda gidiyor:
    /// teslimat anında imza, fotoğraf ve koordinat aynı olayın parçası.
    /// </summary>
    public async Task<Outcome> UpdateActivityAsync(
        Guid taskId, string activityCode,
        double? longitude = null, double? latitude = null,
        Guid? proofFileId = null, string? remarks = null,
        CancellationToken ct = default)
    {
        var body = new
        {
            activityCode,
            longitude,
            latitude,
            proofFileId,
            remarks,
            proofData = (string?)null,
        };

        var response = await SendAsync(HttpMethod.Post, $"/driver/v1/tasks/{taskId}/activity", body, ct);

        if (response is null) return Outcome.Fail(OfflineMessage);

        if (response.IsSuccessStatusCode) return Outcome.Success;

        // 422: geçiş akışça reddedildi ve sunucu gerekçeyi yazıyor. O metni gizleyip
        // kendi cümlemizi koymak, sürücüden neyi yanlış yaptığı bilgisini saklardı.
        if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
        {
            var error = await ReadErrorAsync(response, ct);
            return Outcome.Fail(error ?? "Bu adım şu an yapılamıyor.");
        }

        return Outcome.Fail(response.StatusCode == HttpStatusCode.NotFound
            ? "Bu iş artık size atanmış görünmüyor. Listeyi yenileyin."
            : "İşlem tamamlanamadı. Tekrar deneyin.");
    }

    // ── Barkod ──────────────────────────────────────────────────────────────

    public async Task<(ScanResult? Result, string? Error)> ScanAsync(
        Guid taskId, string barcode, string scanType,
        double? longitude = null, double? latitude = null, CancellationToken ct = default)
    {
        var body = new { barcode, scanType, waypointId = (Guid?)null, latitude, longitude };
        var response = await SendAsync(HttpMethod.Post, $"/driver/v1/tasks/{taskId}/scans", body, ct);

        if (response is null) return (null, OfflineMessage);

        if (!response.IsSuccessStatusCode)
            return (null, response.StatusCode == HttpStatusCode.NotFound
                ? "Bu iş artık size atanmış görünmüyor."
                : "Barkod gönderilemedi.");

        return (await ReadAsync<ScanResult>(response, ct), null);
    }

    // ── Teslim kanıtı ───────────────────────────────────────────────────────

    /// <summary>
    /// İmza ya da fotoğrafı yükler ve siparişe kanıt olarak bağlar.
    ///
    /// <para>Yükleme ve kanıt kaydı sunucuda tek işlem: ikiye bölmek, yüklenmiş ama
    /// hiçbir siparişe bağlanmamış dosyalar bırakırdı — sürücü ikinci çağrıdan önce
    /// kapsama dışına çıktığında olan tam olarak bu.</para>
    /// </summary>
    public async Task<Outcome> UploadProofAsync(
        Guid taskId, Stream content, string fileName, string kind,
        string? remarks = null, CancellationToken ct = default)
    {
        var token = await _session.GetAccessTokenAsync(ct);
        if (token is null) return Outcome.Fail(OfflineMessage);

        try
        {
            using var form = new MultipartFormDataContent();
            using var file = new StreamContent(content);
            file.Headers.ContentType = new MediaTypeHeaderValue(
                fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
            form.Add(file, "file", fileName);

            var query = $"?kind={kind}" +
                        (string.IsNullOrWhiteSpace(remarks) ? "" : $"&remarks={Uri.EscapeDataString(remarks)}");

            using var request = new HttpRequestMessage(
                HttpMethod.Post, $"/driver/v1/tasks/{taskId}/proof{query}") { Content = form };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var response = await Http.SendAsync(request, ct);

            if (response.IsSuccessStatusCode) return Outcome.Success;

            var error = await ReadErrorAsync(response, ct);
            return Outcome.Fail(error ?? "Teslim kanıtı yüklenemedi.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return Outcome.Fail(OfflineMessage);
        }
    }

    // ── Yükleme planı ───────────────────────────────────────────────────────

    /// <summary>Seferin yükleme adımları; plan yoksa (204) ya da ulaşılamazsa null.</summary>
    public async Task<DriverLoadPlan?> GetLoadPlanAsync(CancellationToken ct = default)
    {
        var response = await SendAsync(HttpMethod.Get, "/driver/v1/load-plan", null, ct);

        if (response is null || !response.IsSuccessStatusCode) return null;
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent) return null;

        return await ReadAsync<DriverLoadPlan>(response, ct);
    }

    /// <summary>Adımın kalemlerini yüklendi işaretler ya da işareti geri alır; güncel planı döner.</summary>
    public async Task<(DriverLoadPlan? Plan, string? Error)> SetLoadedAsync(
        Guid planId, IReadOnlyList<Guid> itemIds, bool loaded, CancellationToken ct = default)
    {
        var response = await SendAsync(
            HttpMethod.Post, "/driver/v1/load-plan/loaded", new { planId, itemIds, loaded }, ct);

        if (response is null) return (null, OfflineMessage);
        if (!response.IsSuccessStatusCode)
            return (null, response.StatusCode == System.Net.HttpStatusCode.NotFound
                ? "Yükleme planı değişmiş; listeyi yenileyin."
                : "Yükleme durumu kaydedilemedi.");

        return (await ReadAsync<DriverLoadPlan>(response, ct), null);
    }

    // ── Sürücü ──────────────────────────────────────────────────────────────

    public async Task<Outcome> SetStatusAsync(string status, CancellationToken ct = default)
    {
        var response = await SendAsync(HttpMethod.Post, "/driver/v1/status", new { status }, ct);

        return response is { IsSuccessStatusCode: true }
            ? Outcome.Success
            : Outcome.Fail(response is null ? OfflineMessage : "Durum güncellenemedi.");
    }

    /// <summary>
    /// Sürücünün kendi çalışma-dinlenme durumu. Ulaşılamazsa null: süre göstergesi
    /// görev listesinin yanında ikincil bir bilgi, yokluğu ekranı kapatmamalı.
    /// </summary>
    public async Task<DriverHours?> GetHoursAsync(CancellationToken ct = default)
    {
        var response = await SendAsync(HttpMethod.Get, "/driver/v1/hours", null, ct);

        if (response is null || !response.IsSuccessStatusCode) return null;

        return await ReadAsync<DriverHours>(response, ct);
    }

    /// <summary>
    /// Konum bildirir. Sessizce başarısız oluyor: arka planda saniyede bir çalışan bir
    /// işin kullanıcıya hata göstermesi, ekranı kullanılamaz hâle getirirdi.
    /// </summary>
    public async Task ReportLocationAsync(
        double longitude, double latitude, double? heading = null, double? speed = null,
        double? altitude = null, CancellationToken ct = default)
    {
        var body = new { longitude, latitude, heading, speed, altitude };
        await SendAsync(HttpMethod.Post, "/driver/v1/location", body, ct);
    }

    // ── Sohbet ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Sürücünün kendi konuşması. Konuşma kimliği istenmiyor: sunucu onu oturumdan buluyor,
    /// yani sürücünün başka bir konuşmayı isteyebilmesinin yolu yok.
    /// </summary>
    public async Task<DriverChat?> GetChatAsync(CancellationToken ct = default)
    {
        var response = await SendAsync(HttpMethod.Get, "/driver/v1/messages", null, ct);

        return response is { IsSuccessStatusCode: true }
            ? await ReadAsync<DriverChat>(response, ct)
            : null;
    }

    /// <summary>Okunmamış mesaj sayısı — görev listesindeki rozet, mesajları çekmeden.</summary>
    public async Task<int> GetUnreadCountAsync(CancellationToken ct = default)
    {
        var response = await SendAsync(HttpMethod.Get, "/driver/v1/messages/unread", null, ct);

        if (response is not { IsSuccessStatusCode: true }) return 0;

        // Rozet bilgisi: alınamaması ekranı bozmamalı, sıfır sayılıyor.
        return (await ReadAsync<UnreadCount>(response, ct))?.Count ?? 0;
    }

    public async Task<Outcome> SendMessageAsync(string body, Guid? orderId = null, CancellationToken ct = default)
    {
        var response = await SendAsync(HttpMethod.Post, "/driver/v1/messages", new { body, orderId }, ct);

        return response is { IsSuccessStatusCode: true }
            ? Outcome.Success
            : Outcome.Fail(response is null ? OfflineMessage : "Mesaj gönderilemedi.");
    }

    /// <summary>Okundu işaretler. Sessizce başarısız oluyor: rozetin sıfırlanmaması işi durdurmaz.</summary>
    public async Task MarkChatReadAsync(CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Post, "/driver/v1/messages/read", null, ct);

    private sealed record UnreadCount(int Count);

    // ── Ortak ───────────────────────────────────────────────────────────────

    private const string OfflineMessage = "Sunucuya ulaşılamadı. Bağlantınızı kontrol edin.";

    private async Task<HttpResponseMessage?> SendAsync(
        HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var token = await _session.GetAccessTokenAsync(ct);
        if (token is null) return null;

        try
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            if (body is not null)
                request.Content = JsonContent.Create(body, options: Json);

            return await Http.SendAsync(request, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        try { return await response.Content.ReadFromJsonAsync<T>(Json, ct); }
        catch (Exception e) when (e is JsonException or NotSupportedException) { return default; }
    }

    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var payload = await response.Content.ReadFromJsonAsync<ErrorPayload>(Json, ct);
            return string.IsNullOrWhiteSpace(payload?.Error) ? null : payload.Error;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private sealed record ErrorPayload(string? Error);
}
