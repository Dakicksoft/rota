using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.FreightTariffs;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Pricing;

namespace Rota.Application.Features.ServiceQuotes;

/// <summary>Teklif için koli girdisi (ağırlık/boyut).</summary>
public sealed record QuoteParcelInput(double? Weight = null, string? Size = null);

/// <summary>
/// Navlun matrisi girdisi — tarifesi <c>FreightMatrix</c> olan hesaplamalarda kullanılır.
/// Diğer yöntemlerde yok sayılır.
/// </summary>
public sealed record FreightMatrixInput(
    string? OriginCity, string? DestinationCity, TransportMode? Mode = null,
    double WeightKg = 0, double VolumeM3 = 0, double Desi = 0, int PalletCount = 0,
    Guid? CustomerId = null);

/// <summary>Bir tarifeyi + fee'lerini yükleyip fiyat dökümünü hesaplayan ortak yardımcı.</summary>
internal static class QuoteCalculator
{
    public static async Task<QuoteBreakdown?> ComputeAsync(
        IApplicationDbContext db, Guid serviceRateId, double distanceMeters, int dropCount,
        IReadOnlyList<QuoteParcelInput>? parcels, long? codAmount, DateTime? at,
        CancellationToken cancellationToken, FreightMatrixInput? freight = null)
    {
        var rate = await db.ServiceRates.FirstOrDefaultAsync(r => r.Id == serviceRateId, cancellationToken);
        if (rate is null)
            return null;

        var fees = await db.ServiceRateFees.Where(f => f.ServiceRateId == serviceRateId).ToListAsync(cancellationToken);
        var parcelFees = await db.ServiceRateParcelFees.Where(p => p.ServiceRateId == serviceRateId).ToListAsync(cancellationToken);

        // Navlun matrisi yalnızca o yöntemi kullanan tarifelerde çözülür; diğerlerinde
        // gereksiz sorgu yapmanın anlamı yok.
        long? freightAmount = null;
        string? freightDetails = null;

        if (rate.RateCalculationMethod == RateCalculationMethod.FreightMatrix && freight is not null)
        {
            var match = await FreightTariffLookup.ResolveAsync(
                db,
                new FreightQuery(
                    freight.OriginCity, freight.DestinationCity, freight.Mode,
                    freight.WeightKg, freight.VolumeM3, freight.Desi, freight.PalletCount,
                    DateOnly.FromDateTime(at ?? DateTime.UtcNow)),
                freight.CustomerId, cancellationToken);

            if (match is not null)
            {
                freightAmount = match.Amount;
                freightDetails = match.Description;
            }
        }

        var input = new QuoteInput(
            distanceMeters, dropCount,
            parcels?.Select(p => new ParcelWeight(p.Weight, p.Size)).ToList(),
            codAmount, at,
            FreightMatrixAmount: freightAmount, FreightMatrixDetails: freightDetails);

        return PricingEngine.Calculate(rate, input, fees, parcelFees);
    }
}
