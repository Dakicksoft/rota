using Rota.Application.Common.Interfaces;

namespace Rota.Infrastructure.Packing;

/// <summary>
/// Plan kalitesi — büyük olan iyi. Motorun varyasyon seçimi ve tavlama katmanı aynı ölçütü
/// kullanır; ikisi ayrışsaydı tavlama, motorun zaten elediği bir planı "iyileştirme" sayabilirdi.
///
/// <para>Sığmayan parça sayısı baskın ölçüttür — bir parçayı araca sığdırmak, kalanları biraz
/// daha sıkı yerleştirmekten kıyaslanamayacak kadar değerlidir. Ardından hacim doluluğu, aks
/// dengesi ve son olarak ağırlık merkezinin yanal sapması (yanlara yığılmış yük devrilme
/// riskidir) ayırt eder.</para>
/// </summary>
internal static class PackingScore
{
    public static double Of(BinPackingResult result) =>
        -1_000.0 * result.UnplacedItems.Count
        + result.VolumeUtilizationPercent
        + (result.IsAxleBalanceValid ? 5 : 0)
        - 0.02 * (result.CentreOfGravity?.LateralOffsetPercent ?? 0);
}
