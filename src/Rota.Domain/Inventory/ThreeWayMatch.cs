using Rota.Domain.Entities;

namespace Rota.Domain.Inventory;

/// <summary>Üçlü eşleştirmenin ayrıntısı.</summary>
/// <param name="OrderedTotal">Siparişteki tutar (kuruş).</param>
/// <param name="ReceivedTotal">Teslim alınan miktara karşılık gelen tutar (kuruş).</param>
/// <param name="InvoicedTotal">Faturadaki tutar (kuruş).</param>
public sealed record MatchResultDetail(
    MatchOutcome Outcome, long OrderedTotal, long ReceivedTotal, long InvoicedTotal,
    long Difference, IReadOnlyList<string> Findings)
{
    public bool CanPay => Outcome is MatchOutcome.Matched or MatchOutcome.WithinTolerance;
}

/// <summary>
/// Sipariş – mal kabul – fatura üçlü eşleştirmesi — saf, yan-etkisiz.
///
/// <para><b>Neden üç belge:</b> yalnızca faturaya bakarak ödeme yapmak, sipariş
/// verilmemiş ya da hiç teslim alınmamış malın ödenmesine yol açar. Yalnızca siparişe
/// bakmak da yetmez: sipariş 100 adet olabilir ama 60 adet gelmiştir. Ödenecek tutarın
/// dayanağı <b>teslim alınan</b> miktardır.</para>
///
/// <para>Küçük farklar (navlun, kuruş yuvarlaması) her faturada çıkar; tolerans dışında
/// kalan fark ödemeyi durdurur.</para>
/// </summary>
public static class ThreeWayMatch
{
    /// <summary>Varsayılan tolerans: binde 10 (%1).</summary>
    public const decimal DefaultTolerancePermille = 10m;

    /// <summary>Oransal toleransın altında kalan mutlak fark (kuruş) daima kabul edilir.</summary>
    public const long AbsoluteTolerance = 100;

    /// <summary>
    /// Siparişi, teslim alınanı ve faturayı karşılaştırır.
    /// </summary>
    /// <param name="lines">Sipariş kalemleri — teslim alınan miktarlarıyla.</param>
    /// <param name="invoicedTotal">Fatura tutarı, KDV hariç (kuruş).</param>
    /// <param name="tolerancePermille">Kabul edilen sapma (binde).</param>
    public static MatchResultDetail Evaluate(
        IReadOnlyList<PurchaseOrderLine> lines, long invoicedTotal,
        decimal tolerancePermille = DefaultTolerancePermille)
    {
        var findings = new List<string>();

        var ordered = lines.Sum(l => l.LineTotal);

        // Ödenecek tutarın dayanağı teslim alınan miktardır, sipariş edilen değil.
        var received = lines.Sum(l => (long)Math.Round(
            l.ReceivedQuantity / 1000m * l.UnitPrice, MidpointRounding.AwayFromZero));

        var difference = invoicedTotal - received;

        if (received == 0)
            findings.Add("Hiç mal kabul edilmemiş; faturanın dayanağı yok.");

        foreach (var line in lines.Where(l => !l.IsFullyReceived))
            findings.Add(
                $"{line.Description}: {StockValuation.Format(line.OutstandingQuantity)} eksik teslim.");

        if (difference > 0)
            findings.Add($"Fatura, teslim alınandan {difference / 100m:N2} ₺ fazla.");
        else if (difference < 0)
            findings.Add($"Fatura, teslim alınandan {-difference / 100m:N2} ₺ eksik.");

        var outcome = Classify(received, difference, tolerancePermille);

        return new MatchResultDetail(outcome, ordered, received, invoicedTotal, difference, findings);
    }

    private static MatchOutcome Classify(long received, long difference, decimal tolerancePermille)
    {
        if (difference == 0) return received > 0 ? MatchOutcome.Matched : MatchOutcome.Mismatch;

        // Teslim alınmamış malın faturası hiçbir toleransa girmez.
        if (received == 0) return MatchOutcome.Mismatch;

        var allowed = Math.Max(
            AbsoluteTolerance,
            (long)Math.Round(received * tolerancePermille / 1000m, MidpointRounding.AwayFromZero));

        return Math.Abs(difference) <= allowed ? MatchOutcome.WithinTolerance : MatchOutcome.Mismatch;
    }
}
