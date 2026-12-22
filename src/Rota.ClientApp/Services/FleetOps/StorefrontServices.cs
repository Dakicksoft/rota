using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Mağazalar ────────────────────────────────────────────────────────────────
public sealed record StoreDto(
    Guid Id, string PublicId, string Key, string Name, string? Description, string Slug,
    string? Host, bool Online, string Currency, string TimeZoneId, string? PodMethod,
    Guid? OrderConfigId, string? Options, DateTime? Created);

public sealed record StoreLocationDto(
    Guid Id, string PublicId, Guid StoreId, Guid PlaceId, string Name,
    string? PlaceName, double? Longitude, double? Latitude);

public sealed record StoreHourDto(Guid Id, Guid StoreLocationId, DayOfWeek DayOfWeek, TimeOnly Start, TimeOnly End);

public sealed record StoreDetailDto(
    StoreDto Store, IReadOnlyList<StoreLocationDto> Locations, IReadOnlyList<StoreHourDto> Hours);

public sealed record CreateStoreResponse(Guid Id, string PublicId, string Key);

public sealed class StoreService(IHttpClientFactory httpClientFactory)
{
    /// <summary>
    /// Vitrin kısa adını değiştirir. Hata metnini sunucudan olduğu gibi taşıyor:
    /// "bu ad alınmış" ile "biçim yanlış" kullanıcının farklı şeyler yapmasını gerektiriyor.
    /// </summary>
    public async Task<string?> ChangeSlugAsync(Guid id, string slug, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/storefront/stores/{id}/slug", new { slug }, ct);

        if (response.IsSuccessStatusCode) return null;

        try
        {
            var payload = await response.Content.ReadFromJsonAsync<SlugError>(ct);
            return string.IsNullOrWhiteSpace(payload?.Error) ? "Kısa ad değiştirilemedi." : payload.Error;
        }
        catch
        {
            return "Kısa ad değiştirilemedi.";
        }
    }

    /// <summary>
    /// Mağazanın kendi vitrin alan adını belirler; null ya da boş gönderilirse kaldırılır.
    /// Hata metnini sunucudan olduğu gibi taşıyor.
    /// </summary>
    public async Task<string?> ChangeHostAsync(Guid id, string? host, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/storefront/stores/{id}/host", new { host }, ct);

        if (response.IsSuccessStatusCode) return null;

        try
        {
            var payload = await response.Content.ReadFromJsonAsync<SlugError>(ct);
            return string.IsNullOrWhiteSpace(payload?.Error) ? "Alan adı kaydedilemedi." : payload.Error;
        }
        catch
        {
            return "Alan adı kaydedilemedi.";
        }
    }

    private sealed record SlugError(string? Error);

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<StoreDto>?> GetStoresAsync(
        int page = 1, int pageSize = 50, string? search = null, CancellationToken ct = default)
    {
        var url = $"/int/v1/storefront/stores?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}");
        return await Http.GetFromJsonAsync<PagedResult<StoreDto>>(url, ct);
    }

    public async Task<StoreDetailDto?> GetStoreAsync(Guid id, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<StoreDetailDto>($"/int/v1/storefront/stores/{id}", ct);

    /// <summary>Mağazayı oluşturur; public anahtar yalnızca bu yanıtta döner.</summary>
    public async Task<CreateStoreResponse?> CreateStoreAsync(
        string name, string? description, string currency, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            "/int/v1/storefront/stores", new { name, description, currency }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<CreateStoreResponse>(ct)
            : null;
    }

    public async Task<bool> UpdateStoreAsync(
        Guid id, string name, string? description, string currency, string timeZoneId,
        string? podMethod, bool online, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync($"/int/v1/storefront/stores/{id}",
            new { id, name, description, currency, timeZoneId, podMethod, online }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteStoreAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/storefront/stores/{id}", ct)).IsSuccessStatusCode;

    public async Task<bool> AddLocationAsync(Guid storeId, Guid placeId, string name, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            $"/int/v1/storefront/stores/{storeId}/locations", new { storeId, placeId, name }, ct);
        return response.IsSuccessStatusCode;
    }
}

// ── Ürünler ──────────────────────────────────────────────────────────────────
public sealed record ProductDto(
    Guid Id, string PublicId, Guid StoreId, Guid? CategoryId, string Name, string? Description,
    string Slug, string? Sku, string? Barcode, long Price, long? SalePrice, bool IsOnSale,
    long EffectivePrice, string Currency, bool IsService, bool IsAvailable, bool IsRecommended,
    bool CanPickup, string Status, double? Weight, string? WeightUnit,
    Guid? PrimaryImageFileId, DateTime? Created);

public sealed record ProductVariantOptionDto(
    Guid Id, string PublicId, Guid ProductVariantId, string Name, string? Description, long AdditionalCost);

public sealed record ProductVariantDto(
    Guid Id, string PublicId, Guid ProductId, string Name, string? Description,
    bool IsMultiselect, bool IsRequired, int? Min, int? Max, IReadOnlyList<ProductVariantOptionDto> Options);

public sealed record ProductAddonDto(
    Guid Id, string PublicId, Guid CategoryId, string Name, string? Description,
    long Price, long? SalePrice, bool IsOnSale, long EffectivePrice);

public sealed record ProductDetailDto(
    ProductDto Product, IReadOnlyList<ProductVariantDto> Variants, IReadOnlyList<ProductAddonDto> Addons);

public sealed record StoreCategoryDto(
    Guid Id, string PublicId, string Name, string? Description, string Slug,
    Guid? OwnerId, string? OwnerType, Guid? ParentId, int Order);

public sealed class ProductService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<ProductDto>?> GetProductsAsync(
        int page = 1, int pageSize = 50, Guid? storeId = null, string? status = null,
        string? search = null, CancellationToken ct = default)
    {
        var url = $"/int/v1/storefront/products?page={page}&pageSize={pageSize}"
                  + (storeId is null ? "" : $"&storeId={storeId}")
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={Uri.EscapeDataString(status)}")
                  + (string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}");
        return await Http.GetFromJsonAsync<PagedResult<ProductDto>>(url, ct);
    }

    public async Task<ProductDetailDto?> GetProductAsync(Guid id, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<ProductDetailDto>($"/int/v1/storefront/products/{id}", ct);

    public async Task<bool> CreateProductAsync(
        Guid storeId, string name, long price, string? description, Guid? categoryId,
        string? sku, double? weight, string status, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/storefront/products",
            new { storeId, name, price, description, categoryId, sku, weight, weightUnit = "kg", status }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateProductAsync(
        Guid id, string name, long price, string? description, Guid? categoryId, string? sku,
        long? salePrice, bool isAvailable, bool isRecommended, bool canPickup, string status,
        CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync($"/int/v1/storefront/products/{id}",
            new { id, name, price, description, categoryId, sku, barcode = (string?)null,
                  salePrice, isAvailable, isRecommended, canPickup, status }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteProductAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/storefront/products/{id}", ct)).IsSuccessStatusCode;

    public async Task<List<StoreCategoryDto>?> GetCategoriesAsync(Guid? storeId = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<StoreCategoryDto>>(
            "/int/v1/storefront/categories?ownerType=store" + (storeId is null ? "" : $"&ownerId={storeId}"), ct);

    public async Task<bool> CreateCategoryAsync(string name, Guid? storeId, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/storefront/categories",
            new { name, ownerId = storeId, ownerType = "store" }, ct);
        return response.IsSuccessStatusCode;
    }
}

// ── Ödeme geçitleri ──────────────────────────────────────────────────────────
public sealed record GatewayDto(
    Guid Id, string PublicId, Guid StoreId, string Name, string? Description, string Code,
    string Type, bool Sandbox, bool IsActive, bool HasConfig);

public sealed class GatewayService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<GatewayDto>?> GetGatewaysAsync(Guid? storeId = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<GatewayDto>>(
            "/int/v1/storefront/gateways" + (storeId is null ? "" : $"?storeId={storeId}"), ct);

    /// <summary>
    /// Geçit oluşturur. <paramref name="configJson"/> sağlayıcı kimlik bilgilerini taşır ve
    /// listeleme yanıtlarında geri dönmez — yalnızca burada gönderilir.
    /// </summary>
    public async Task<bool> CreateGatewayAsync(
        Guid storeId, string name, string code, string type, bool sandbox,
        string? configJson, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/storefront/gateways",
            new { storeId, name, code, type, sandbox, configJson }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteGatewayAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/storefront/gateways/{id}", ct)).IsSuccessStatusCode;
}
