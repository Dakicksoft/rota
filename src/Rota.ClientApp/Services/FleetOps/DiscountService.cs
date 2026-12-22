using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Kupon ve kampanya ────────────────────────────────────────────────────────
// Tip sunucudaki enum adıyla string olarak taşınır.
public sealed record DiscountDto(
    Guid Id, string PublicId, string Code, string Name, string? Description,
    string Type, long Value, long? MaxDiscountAmount, long MinimumSubtotal,
    DateTime? StartsAt, DateTime? EndsAt, int? UsageLimit, int? PerCustomerLimit,
    int UsedCount, Guid? StoreId, bool IsActive, DateTime? Created);

public sealed record DiscountUsageDto(
    Guid DiscountId, string Code, string Name, int RedemptionCount,
    long TotalDiscount, long TotalSubtotal);

public sealed class DiscountService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<DiscountDto>?> GetAsync(bool activeOnly = false, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<DiscountDto>>(
            $"/int/v1/discounts?activeOnly={(activeOnly ? "true" : "false")}", ct);

    public async Task<List<DiscountUsageDto>?> GetUsageAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<DiscountUsageDto>>("/int/v1/discounts/usage", ct);

    /// <summary>Kod zaten kullanılıyorsa sunucu 409 döner; bu durumda false gelir.</summary>
    public async Task<bool> CreateAsync(
        string code, string name, string type, long value, long minimumSubtotal,
        long? maxDiscountAmount, DateTime? startsAt, DateTime? endsAt,
        int? usageLimit, int? perCustomerLimit, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync("/int/v1/discounts", new
        {
            code, name, type, value, minimumSubtotal, maxDiscountAmount,
            startsAt, endsAt, usageLimit, perCustomerLimit,
            storeId = (Guid?)null, description = (string?)null,
        }, ct)).IsSuccessStatusCode;

    public async Task<bool> SetActiveAsync(DiscountDto discount, bool active, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/discounts/{discount.Id}", new
        {
            code = discount.Code, name = discount.Name, type = discount.Type,
            value = discount.Value, minimumSubtotal = discount.MinimumSubtotal,
            maxDiscountAmount = discount.MaxDiscountAmount,
            startsAt = discount.StartsAt, endsAt = discount.EndsAt,
            usageLimit = discount.UsageLimit, perCustomerLimit = discount.PerCustomerLimit,
            storeId = discount.StoreId, description = discount.Description, isActive = active,
        }, ct)).IsSuccessStatusCode;

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/discounts/{id}", ct)).IsSuccessStatusCode;
}
