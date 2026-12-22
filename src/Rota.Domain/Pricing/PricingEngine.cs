using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Domain.Pricing;

public sealed record ParcelWeight(double? Weight = null, string? Size = null);

/// <summary>Fiyatlandırma girdisi — mesafe/durak/koli/COD/zaman.</summary>
public sealed record QuoteInput(
    double DistanceMeters = 0, int DropCount = 0,
    IReadOnlyList<ParcelWeight>? Parcels = null, long? CodAmount = null, DateTime? At = null,
    /// <summary>
    /// Navluna uygulanacak yakıt farkı yüzdesi. Kademe eşleştirmesi çağıran tarafta yapılır
    /// (<see cref="FuelSurchargeBracket.ResolvePercent"/>) — motor saf kalsın diye tarife
    /// tablosu buraya girmiyor.
    /// </summary>
    decimal FuelSurchargePercent = 0m,
    /// <summary>Siparişe eklenmiş, faturalanabilir ek hizmet kalemleri (kuruş).</summary>
    IReadOnlyList<AccessorialLine>? Accessorials = null,
    /// <summary>
    /// Navlun tarife matrisinden çözülmüş taşıma ücreti (kuruş) ve açıklaması. Eşleştirmeyi
    /// çağıran taraf yapar (<see cref="FreightTariffResolver.Resolve"/>) — yakıt farkında
    /// olduğu gibi, motor tarife tablosunu tanımaz.
    /// </summary>
    long? FreightMatrixAmount = null,
    string? FreightMatrixDetails = null);

/// <summary>Teklife eklenecek ek hizmet kalemi — tutar zaten hesaplanmış hâlde gelir.</summary>
public sealed record AccessorialLine(AccessorialType Type, string Description, long Amount);

public sealed record QuoteLine(string Code, string Details, long Amount, string Currency);

/// <summary>Fiyat dökümü — satır kalemleri + toplam (kuruş).</summary>
public sealed record QuoteBreakdown(long Total, string Currency, IReadOnlyList<QuoteLine> Lines);

/// <summary>
/// Fiyatlandırma motoru (Fleetbase <c>ServiceRate.quote</c> karşılığı) — saf, yan-etkisiz. Taşıma
/// ücretini <see cref="RateCalculationMethod"/>'a göre hesaplar, üzerine COD ve yoğun saat ücretini
/// satır kalemi olarak ekler. Tüm tutarlar kuruş (long).
/// </summary>
public static class PricingEngine
{
    public static QuoteBreakdown Calculate(
        ServiceRate rate, QuoteInput input,
        IReadOnlyList<ServiceRateFee>? fees = null, IReadOnlyList<ServiceRateParcelFee>? parcelFees = null)
    {
        var currency = rate.Currency;
        var lines = new List<QuoteLine>();

        var baseFee = rate.RateCalculationMethod switch
        {
            RateCalculationMethod.FixedRate => rate.BaseFee ?? 0,
            RateCalculationMethod.PerMeter => PerMeterFee(rate, input),
            RateCalculationMethod.PerDrop => (rate.BaseFee ?? 0) + (rate.PerUnitFee ?? 0) * Math.Max(0, input.DropCount),
            RateCalculationMethod.MultiZoneDistance => MultiZoneFee(rate, input, fees),
            RateCalculationMethod.Parcel => ParcelFeeTotal(rate, input, parcelFees),
            RateCalculationMethod.Algorithm => rate.BaseFee ?? 0,
            // Matris çözülemediyse tarifenin taban ücretine düşülür: eşleşmeyen güzergâh
            // teklifin sıfır çıkmasına değil, taban fiyata dönmelidir.
            RateCalculationMethod.FreightMatrix => input.FreightMatrixAmount ?? rate.BaseFee ?? 0,
            _ => rate.BaseFee ?? 0,
        };

        var baseDetails = rate.RateCalculationMethod == RateCalculationMethod.FreightMatrix
                          && !string.IsNullOrWhiteSpace(input.FreightMatrixDetails)
            ? $"Taşıma ücreti — {input.FreightMatrixDetails}"
            : "Taşıma ücreti";

        lines.Add(new QuoteLine("BASE", baseDetails, baseFee, currency));

        if (rate.HasCodFee && input.CodAmount is { } cod && cod > 0)
        {
            var codFee = IsPercent(rate.CodCalculationMethod)
                ? (long)Math.Round(cod * (rate.CodPercent ?? 0) / 100.0)
                : rate.CodFlatFee ?? 0;
            if (codFee > 0)
                lines.Add(new QuoteLine("COD", "Kapıda ödeme ücreti", codFee, currency));
        }

        if (rate.HasPeakHoursFee && IsPeak(rate, input.At))
        {
            var peakFee = IsPercent(rate.PeakHoursCalculationMethod)
                ? (long)Math.Round(baseFee * (rate.PeakHoursPercent ?? 0) / 100.0)
                : rate.PeakHoursFlatFee ?? 0;
            if (peakFee > 0)
                lines.Add(new QuoteLine("PEAK", "Yoğun saat ücreti", peakFee, currency));
        }

        // Yakıt farkı yalnızca taşıma ücreti üzerinden hesaplanır — COD ve yoğun saat
        // kalemlerine zam uygulamak müşteriye çifte yansıtma olur.
        if (input.FuelSurchargePercent > 0 && baseFee > 0)
        {
            var fuelFee = (long)Math.Round(baseFee * input.FuelSurchargePercent / 100m, MidpointRounding.AwayFromZero);
            if (fuelFee > 0)
                lines.Add(new QuoteLine("FUEL",
                    $"Yakıt farkı (%{input.FuelSurchargePercent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)})",
                    fuelFee, currency));
        }

        // Ek hizmetler en sonda: yakıt farkına dâhil edilmezler, kendi tutarlarıyla eklenirler.
        if (input.Accessorials is { Count: > 0 } accessorials)
            foreach (var accessorial in accessorials.Where(a => a.Amount > 0))
                lines.Add(new QuoteLine(
                    $"ACC_{accessorial.Type}".ToUpperInvariant(), accessorial.Description,
                    accessorial.Amount, currency));

        var total = lines.Sum(l => l.Amount);
        return new QuoteBreakdown(total, currency, lines);
    }

    private static long PerMeterFee(ServiceRate rate, QuoteInput input)
    {
        var distanceInUnits = input.DistanceMeters / UnitFactor(rate.PerUnitType);
        return (rate.BaseFee ?? 0) + (long)Math.Round((rate.PerUnitFee ?? 0) * distanceInUnits);
    }

    private static long MultiZoneFee(ServiceRate rate, QuoteInput input, IReadOnlyList<ServiceRateFee>? fees)
    {
        var baseFee = rate.BaseFee ?? 0;
        if (fees is null || fees.Count == 0)
            return baseFee;

        var distanceInUnits = input.DistanceMeters / UnitFactor(rate.PerUnitType);

        var match = fees
                        .Where(f => !f.IsFallback
                                    && (f.Min is null || distanceInUnits >= f.Min)
                                    && (f.Max is null || distanceInUnits <= f.Max))
                        .OrderByDescending(f => f.Priority)
                        .FirstOrDefault()
                    ?? fees.FirstOrDefault(f => f.IsFallback);

        return baseFee + (match?.Fee ?? 0);
    }

    private static long ParcelFeeTotal(ServiceRate rate, QuoteInput input, IReadOnlyList<ServiceRateParcelFee>? parcelFees)
    {
        var baseFee = rate.BaseFee ?? 0;
        if (parcelFees is null || parcelFees.Count == 0 || input.Parcels is null)
            return baseFee;

        long sum = 0;
        foreach (var parcel in input.Parcels)
            sum += MatchParcelFee(parcel, parcelFees)?.Fee ?? 0;

        return baseFee + sum;
    }

    private static ServiceRateParcelFee? MatchParcelFee(ParcelWeight parcel, IReadOnlyList<ServiceRateParcelFee> fees)
    {
        if (!string.IsNullOrWhiteSpace(parcel.Size))
        {
            var bySize = fees.FirstOrDefault(f => string.Equals(f.Size, parcel.Size, StringComparison.OrdinalIgnoreCase));
            if (bySize is not null)
                return bySize;
        }

        if (parcel.Weight is { } weight)
            return fees
                .Where(f => f.MaxWeight is null || weight <= f.MaxWeight)
                .OrderBy(f => f.MaxWeight ?? double.MaxValue)
                .FirstOrDefault();

        return fees.FirstOrDefault();
    }

    private static bool IsPeak(ServiceRate rate, DateTime? at)
    {
        if (rate.PeakHoursStart is not { } start || rate.PeakHoursEnd is not { } end)
            return true; // saat penceresi tanımsızsa yoğun-saat ücreti hep uygulanır

        var time = TimeOnly.FromDateTime(at ?? DateTime.UtcNow);
        return start <= end
            ? time >= start && time <= end
            : time >= start || time <= end; // gece yarısını aşan pencere
    }

    private static bool IsPercent(string? method) =>
        string.Equals(method, "percent", StringComparison.OrdinalIgnoreCase);

    private static double UnitFactor(string? unit) => unit?.ToLowerInvariant() switch
    {
        "m" => 1.0,
        "mi" => 1609.344,
        _ => 1000.0, // "km" varsayılan
    };
}
