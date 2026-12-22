using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Navlun tarife matrisi ────────────────────────────────────────────────────
// Esas (Shipment/Ton/CubicMetre/Desi/ChargeableKg/Pallet) ve mod sunucudaki enum
// adlarıyla string olarak taşınır.
public sealed record FreightBracketDto(
    Guid Id, double MinQuantity, double? MaxQuantity, long UnitPrice, long? FlatPrice);

public sealed record FreightLaneDto(
    Guid Id, Guid TariffId, string OriginCity, string DestinationCity, string? Mode,
    string Basis, long MinimumCharge, int? TransitDays, string? Notes,
    List<FreightBracketDto> Brackets);

public sealed record FreightTariffDto(
    Guid Id, string PublicId, string Name, string Currency, Guid? CustomerId,
    DateOnly? ValidFrom, DateOnly? ValidTo, bool IsActive, int Priority, string? Notes,
    int LaneCount, DateTime? Created);

public sealed record FreightQuoteResultDto(
    bool Matched, long Amount, string Currency, string? TariffName, string? Description,
    string? OriginCity, string? DestinationCity, string? Basis, double Quantity,
    bool MinimumApplied, int? TransitDays);

public sealed class FreightTariffService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<FreightTariffDto>?> GetTariffsAsync(
        bool activeOnly = false, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<FreightTariffDto>>(
            $"/int/v1/freight-tariffs?activeOnly={(activeOnly ? "true" : "false")}", ct);

    public async Task<bool> CreateTariffAsync(
        string name, string currency, Guid? customerId, DateOnly? validFrom, DateOnly? validTo,
        int priority, string? notes, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync("/int/v1/freight-tariffs",
            new { name, currency, customerId, validFrom, validTo, priority, notes }, ct))
            .IsSuccessStatusCode;

    public async Task<bool> UpdateTariffAsync(
        Guid id, string name, string currency, DateOnly? validFrom, DateOnly? validTo,
        int priority, string? notes, bool isActive, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/freight-tariffs/{id}",
            new { name, currency, validFrom, validTo, priority, notes, isActive }, ct))
            .IsSuccessStatusCode;

    public async Task<bool> DeleteTariffAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/freight-tariffs/{id}", ct)).IsSuccessStatusCode;

    public async Task<List<FreightLaneDto>?> GetLanesAsync(Guid tariffId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<FreightLaneDto>>(
            $"/int/v1/freight-tariffs/{tariffId}/lanes", ct);

    public async Task<bool> UpsertLaneAsync(
        Guid tariffId, Guid? laneId, string? originCity, string? destinationCity, string basis,
        string? mode, long minimumCharge, int? transitDays, string? notes,
        CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/freight-tariffs/{tariffId}/lanes",
            new { laneId, originCity, destinationCity, basis, mode, minimumCharge, transitDays, notes }, ct))
            .IsSuccessStatusCode;

    public async Task<bool> DeleteLaneAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/freight-tariffs/lanes/{id}", ct)).IsSuccessStatusCode;

    public async Task<bool> UpsertBracketAsync(
        Guid laneId, Guid? bracketId, double minQuantity, double? maxQuantity,
        long unitPrice, long? flatPrice, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/freight-tariffs/lanes/{laneId}/brackets",
            new { bracketId, minQuantity, maxQuantity, unitPrice, flatPrice }, ct))
            .IsSuccessStatusCode;

    public async Task<bool> DeleteBracketAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/freight-tariffs/brackets/{id}", ct)).IsSuccessStatusCode;

    public async Task<FreightQuoteResultDto?> QuoteAsync(
        string? originCity, string? destinationCity, string? mode, double weightKg,
        double volumeM3, double desi, int palletCount, Guid? customerId = null,
        CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/freight-tariffs/quote", new
        {
            originCity, destinationCity, mode, weightKg, volumeM3, desi, palletCount,
            customerId, on = (DateOnly?)null,
        }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<FreightQuoteResultDto>(ct)
            : null;
    }
}
