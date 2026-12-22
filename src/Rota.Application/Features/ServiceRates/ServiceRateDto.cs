using System.Linq.Expressions;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.ServiceRates;

/// <summary>Hizmet tarifesi.</summary>
/// <param name="CodCalculationMethod"><c>flat</c> | <c>percent</c>; yüzde tahsil edilen tutar üzerinden.</param>
/// <param name="PeakHoursCalculationMethod"><c>flat</c> | <c>percent</c>; yüzde <b>navlun</b> üzerinden.</param>
/// <param name="PeakHoursStart">Pencere boşsa yoğun saat ücreti her saat uygulanır.</param>
public sealed record ServiceRateDto(
    Guid Id, string PublicId, string ServiceName, string? ServiceType, string RateCalculationMethod,
    long? BaseFee, long? PerUnitFee, string? PerUnitType, string Currency,
    bool HasCodFee, bool HasPeakHoursFee, Guid? ServiceAreaId, Guid? ZoneId, DateTime? Created,
    string? CodCalculationMethod = null, long? CodFlatFee = null, double? CodPercent = null,
    string? PeakHoursCalculationMethod = null, long? PeakHoursFlatFee = null,
    double? PeakHoursPercent = null, TimeOnly? PeakHoursStart = null, TimeOnly? PeakHoursEnd = null)
{
    /// <summary>
    /// Yöntemin Türkçe karşılığı. Ekran bunu basıyor; ham kod (<c>PerMeter</c>) yalnızca
    /// makine tarafında kalıyor.
    ///
    /// <para>Hesaplanan özellik, projeksiyonun parçası değil: projeksiyon SQL'e çevriliyor
    /// ve <see cref="ServiceRate.Label"/> orada çalışamaz. Etiketin sunucuda üretilmesi
    /// projenin geneliyle aynı: aynı metnin iki yerde yaşaması zamanla ayrışmaya yol
    /// açardı.</para>
    /// </summary>
    public string MethodLabel =>
        Enum.TryParse<RateCalculationMethod>(RateCalculationMethod, out var method)
            ? ServiceRate.Label(method)
            : RateCalculationMethod;
}

internal static class ServiceRateProjections
{
    public static readonly Expression<Func<ServiceRate, ServiceRateDto>> ToDto = r => new ServiceRateDto(
        r.Id, r.PublicId, r.ServiceName, r.ServiceType, r.RateCalculationMethod.ToString(),
        r.BaseFee, r.PerUnitFee, r.PerUnitType, r.Currency,
        r.HasCodFee, r.HasPeakHoursFee, r.ServiceAreaId, r.ZoneId, r.Created,
        r.CodCalculationMethod, r.CodFlatFee, r.CodPercent,
        r.PeakHoursCalculationMethod, r.PeakHoursFlatFee, r.PeakHoursPercent,
        r.PeakHoursStart, r.PeakHoursEnd);
}
