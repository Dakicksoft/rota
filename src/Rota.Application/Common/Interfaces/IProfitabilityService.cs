using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Sefer kâr/zarar dökümü. Tüm tutarlar kuruş.</summary>
public sealed record TripProfitability(
    Guid ManifestId, string ManifestPublicId, DateTime? CompletedAt,
    string? OriginCity, string? DestinationCity, string? VehiclePlate, int OrderCount,
    // Gelir
    long InvoicedRevenue, long UninvoicedRevenue, long TotalRevenue,
    // Gider
    long FuelCost, long TollCost, long DriverCost, long OtherExpenses,
    long CarrierCost, long TotalCost,
    // Sonuç
    long Profit, decimal MarginPercent,
    IReadOnlyList<ProfitabilityLine> Breakdown,
    StandardComparison? Standard);

/// <summary>Kâr dökümündeki tek kalem.</summary>
public sealed record ProfitabilityLine(string Category, string Description, long Amount, bool IsRevenue);

/// <summary>Gerçekleşen ile standart maliyetin karşılaştırması.</summary>
public sealed record StandardComparison(
    Guid StandardCostId, double StandardDistanceKm, double? ActualDistanceKm,
    long StandardFuelCost, long ActualFuelCost,
    long StandardTollCost, long ActualTollCost,
    long StandardDriverCost, long ActualDriverCost,
    long StandardTotalCost, long ActualTotalCost,
    long StandardRevenue, long ActualRevenue,
    long CostVariance, long RevenueVariance);

/// <summary>Dönem özeti — hangi güzergâh kazandırıyor, hangisi zarar ettiriyor.</summary>
public sealed record ProfitabilitySummary(
    int TripCount, long TotalRevenue, long TotalCost, long TotalProfit, decimal AverageMarginPercent,
    IReadOnlyList<RouteProfitability> ByRoute);

public sealed record RouteProfitability(
    string Route, int TripCount, long Revenue, long Cost, long Profit, decimal MarginPercent);

/// <summary>
/// Sefer kârlılığı: gelir ile giderin karşılaştırılması ve standart maliyetle sapma analizi.
///
/// <para>Sistemde yakıt raporu vardı ama harcırah ve geçiş ücreti tutulmuyordu, sefer başına
/// gelir-gider karşılaştırması hiç yoktu — yani hangi güzergâhın zarar ettirdiği
/// bilinmiyordu.</para>
/// </summary>
public interface IProfitabilityService
{
    /// <summary>Bir seferin kâr/zarar dökümü; standart maliyet tanımlıysa karşılaştırma da döner.</summary>
    Task<TripProfitability?> GetTripAsync(Guid manifestId, CancellationToken ct = default);

    /// <summary>Dönem özeti ve güzergâh bazlı kârlılık sıralaması.</summary>
    Task<ProfitabilitySummary> GetSummaryAsync(
        DateTime from, DateTime to, CancellationToken ct = default);

    /// <summary>Sefere uyan standart maliyet kaydını bulur (güzergâh + araç tipi).</summary>
    Task<StandardCost?> ResolveStandardAsync(Guid manifestId, CancellationToken ct = default);
}
