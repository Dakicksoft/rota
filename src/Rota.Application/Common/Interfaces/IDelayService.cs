using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Gecikme değerlendirmesinin sonucu.</summary>
public sealed record DelayEvaluationResult(
    int Created, int Updated, int Cleared, int TotalMinutesLate);

/// <summary>Bir taşıyıcının randevu performansı (OTIF ölçüsünün temeli).</summary>
public sealed record DelayStatistics(
    int TotalStops, int OnTimeStops, int LateStops, int TotalMinutesLate,
    double OnTimePercent, IReadOnlyDictionary<DelayFaultParty, int> ByFault);

/// <summary>
/// Randevu gecikmelerinin tespiti ve sorumluluk kaydı.
///
/// <para>Gecikme, fiili varış ile randevunun bağlayıcı son anı karşılaştırılarak bulunur.
/// Sorumluluk sebep kodundan <b>önerilir</b> ama otomatik kesinleşmez — kimin kusuru olduğu
/// para konuşulan bir karardır, operatör onaylamalıdır.</para>
/// </summary>
public interface IDelayService
{
    /// <summary>
    /// Siparişin duraklarını değerlendirir: geciken duraklara kayıt açar, mevcut kayıtları
    /// günceller, gecikmesi kalmayanları (varış damgası düzeltilmişse) siler.
    /// Operatörün sorumluluk atadığı kayıtlara dokunmaz.
    /// </summary>
    Task<DelayEvaluationResult> EvaluateOrderAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>Gecikmeye sorumluluk ve sebep atar.</summary>
    Task<bool> AssignFaultAsync(
        Guid delayId, DelayFaultParty? faultParty, DelayReason? reason = null,
        string? description = null, CancellationToken ct = default);

    Task<bool> SetDisputedAsync(Guid delayId, bool disputed, CancellationToken ct = default);

    /// <summary>
    /// Dönem içindeki randevu performansı. <paramref name="vendorId"/> verilirse yalnızca
    /// o taşıyıcının seferleri sayılır — taşeron seçimini veriye dayandırmak için.
    /// </summary>
    Task<DelayStatistics> GetStatisticsAsync(
        DateTime from, DateTime to, Guid? vendorId = null, CancellationToken ct = default);
}
