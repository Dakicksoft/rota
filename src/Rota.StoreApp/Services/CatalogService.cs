using System.Net.Http.Headers;
using System.Net.Http.Json;
using Blazored.LocalStorage;

namespace Rota.StoreApp.Services;

public sealed record ProductDto(
    Guid Id, string Name, string? Description, string Slug, string? Sku,
    long Price, long? SalePrice, bool IsOnSale, long EffectivePrice, string Currency,
    bool IsService, bool IsAvailable, Guid? PrimaryImageFileId);

public sealed record PagedProducts(List<ProductDto> Items, int CurrentPage, int TotalItems, int TotalPages);

public sealed record CategoryDto(Guid Id, string Name, string? Description, string Slug, Guid? ParentId, int Order);

public sealed record CartItemDto(
    string Id, Guid ProductId, string Name, int Quantity, long UnitPrice, long Subtotal);

public sealed record CartDto(
    Guid Id, string PublicId, List<CartItemDto> Items, int TotalItems, long Subtotal, string Currency);

/// <summary>
/// Vitrinin katalog ve sepet çağrıları.
///
/// <para>Cihaz kimliği tarayıcıda saklanıyor: ziyaretçi giriş yapmadan alışverişe
/// başlayabilmeli ve sayfayı yenilediğinde sepetini kaybetmemeli. Giriş yaptığında
/// sunucu sepeti müşteriye bağlıyor.</para>
/// </summary>
public sealed class CatalogService(IHttpClientFactory httpClientFactory, ILocalStorageService storage)
{
    private const string DeviceKey = "rota-store-device";

    private HttpClient Http => httpClientFactory.CreateClient("store");

    public async Task<PagedProducts?> GetProductsAsync(
        int page = 1, Guid? categoryId = null, string? search = null, CancellationToken ct = default)
    {
        var query = $"?page={page}&pageSize=24"
                    + (categoryId is { } c ? $"&categoryId={c}" : "")
                    + (string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}");

        return await SafeAsync(() => Http.GetFromJsonAsync<PagedProducts>($"/storefront/v1/products{query}", ct));
    }

    public async Task<List<CategoryDto>?> GetCategoriesAsync(CancellationToken ct = default) =>
        await SafeAsync(() => Http.GetFromJsonAsync<List<CategoryDto>>("/storefront/v1/categories", ct));

    // ── Sepet ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Sepeti getirir; yoksa açar.
    ///
    /// <para>Sunucuya sepet kimliği değil <b>cihaz kimliği</b> gönderiliyor: uç
    /// "bu cihazın sepetini ver, yoksa aç" sözleşmesine sahip. Sepet kimliğini saklamak,
    /// sepetin süresi dolduğunda 404 alıp yeniden açmak demekti; cihaz kimliğiyle sunucu
    /// süresi geçmiş sepeti kendisi boşaltıp uzatıyor ve tek istek yetiyor.</para>
    /// </summary>
    public async Task<CartDto?> GetOrCreateCartAsync(CancellationToken ct = default)
    {
        var deviceId = await GetDeviceIdAsync(ct);

        return await PostAsync<CartDto>("/storefront/v1/carts",
            new { uniqueIdentifier = deviceId, currency = "TRY" }, ct);
    }

    /// <summary>Cihazı tanıyan kalıcı kimlik — ziyaretçi giriş yapmadan da sepetini koruyor.</summary>
    private async Task<string> GetDeviceIdAsync(CancellationToken ct)
    {
        try
        {
            var existing = await storage.GetItemAsync<string>(DeviceKey, ct);
            if (!string.IsNullOrWhiteSpace(existing)) return existing;
        }
        catch
        {
            // Bozuk kayıt: yenisini üretmek, açılışta hata göstermekten iyi.
        }

        var created = Guid.NewGuid().ToString("n");
        await storage.SetItemAsync(DeviceKey, created, ct);
        return created;
    }

    public async Task<CartDto?> AddItemAsync(Guid cartId, Guid productId, int quantity, CancellationToken ct = default) =>
        await PostAsync<CartDto>($"/storefront/v1/carts/{cartId}/items", new { productId, quantity }, ct);

    public async Task<CartDto?> UpdateItemAsync(Guid cartId, string lineItemId, int quantity, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/storefront/v1/carts/{cartId}/items/{lineItemId}", new { quantity }, ct);

        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<CartDto>(ct) : null;
    }

    public async Task<CartDto?> RemoveItemAsync(Guid cartId, string lineItemId, CancellationToken ct = default)
    {
        var response = await Http.DeleteAsync($"/storefront/v1/carts/{cartId}/items/{lineItemId}", ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<CartDto>(ct) : null;
    }


    private async Task<T?> PostAsync<T>(string path, object body, CancellationToken ct)
    {
        try
        {
            var response = await Http.PostAsJsonAsync(path, body, ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<T>(ct) : default;
        }
        catch (HttpRequestException)
        {
            return default;
        }
    }

    private static async Task<T?> SafeAsync<T>(Func<Task<T?>> call)
    {
        try { return await call(); }
        catch (HttpRequestException) { return default; }
    }
}

/// <summary>
/// Her isteğe mağaza anahtarını ve varsa müşteri jetonunu ekler.
///
/// <para>Anahtar giriş yapılmamışken de gerekli: katalog ve sepet uçları hangi mağazada
/// olduğunu ondan öğreniyor.</para>
/// </summary>
public sealed class StoreAuthHandler(StoreTokenHolder tokens, StoreOptions options) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.StoreKey);

        // Jeton tekil taşıyıcıdan okunuyor; kimlik sağlayıcısını bu işleyicinin kapsamından
        // çözmek başka bir örnek verir ve jeton hiç görünmezdi (bkz. StoreTokenHolder).
        if (tokens.Token is { Length: > 0 } token)
            request.Headers.TryAddWithoutValidation("Customer-Token", token);

        return await base.SendAsync(request, cancellationToken);
    }
}
