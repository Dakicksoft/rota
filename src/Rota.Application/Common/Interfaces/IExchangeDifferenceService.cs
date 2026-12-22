using Rota.Domain.Ledger;

namespace Rota.Application.Common.Interfaces;

/// <summary>Tek bir belgenin değerleme sonucu.</summary>
/// <param name="DocumentNo">Fatura ya da hakediş numarası.</param>
/// <param name="Currency">Belgenin para birimi.</param>
/// <param name="OpenAmount">Açık tutar, döviz cinsinden kuruş.</param>
/// <param name="BookedRate">Belgenin kaydedildiği kur.</param>
/// <param name="ValuationRate">Değerleme günündeki kur.</param>
public sealed record RevaluationLine(
    Guid DocumentId, string DocumentType, string DocumentNo, string PartyName,
    string Currency, long OpenAmount, decimal BookedRate, decimal ValuationRate,
    long DifferenceBase, bool IsGain);

/// <summary>Dönem sonu değerlemesinin özeti.</summary>
public sealed record RevaluationResult(
    DateOnly AsOf, IReadOnlyList<RevaluationLine> Lines, long TotalGain, long TotalLoss,
    int Posted, IReadOnlyList<string> Skipped)
{
    public long Net => TotalGain - TotalLoss;
    public static RevaluationResult Empty(DateOnly asOf) => new(asOf, [], 0, 0, 0, []);
}

/// <summary>
/// Kur farkı muhasebesi.
///
/// <para><b>Neden ayrı servis:</b> döviz faturası kesildiği kurla deftere girer, tahsil
/// edildiği gün kur başkadır. Aradaki fark uydurma bir düzeltme değil, ayrı bir gelir
/// ya da giderdir (646/656) ve beyannameye öyle girer. Aynı hesap dönem sonunda açık
/// kalan bakiyeler için de yapılır — VUK 280 gereği.</para>
/// </summary>
public interface IExchangeDifferenceService
{
    /// <summary>
    /// Döviz cinsinden bir tahsilat/ödemenin kur farkını yazar. Fark sıfırsa kayıt
    /// üretilmez.
    /// </summary>
    /// <param name="amount">Ödenen tutar, döviz cinsinden kuruş.</param>
    /// <param name="bookedRate">Belgenin kaydedildiği kur.</param>
    /// <param name="settlementRate">Ödeme günündeki kur.</param>
    Task<ExchangeDifference?> RecordSettlementAsync(
        Guid documentId, string documentType, string documentNo, string currency,
        long amount, decimal bookedRate, decimal settlementRate, ExposureKind exposure,
        DateOnly entryDate, CancellationToken ct = default);

    /// <summary>
    /// Dönem sonu değerlemesi: açık döviz alacak ve borçları verilen tarihteki kurla
    /// yeniden değerler.
    /// </summary>
    /// <param name="post">
    /// <c>false</c> ise yalnızca hesaplar — muhasebeye yazmadan önce görmek için.
    /// </param>
    Task<RevaluationResult> RevalueAsync(
        DateOnly asOf, bool post = false, CancellationToken ct = default);
}
