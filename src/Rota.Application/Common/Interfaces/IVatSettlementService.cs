namespace Rota.Application.Common.Interfaces;

/// <summary>
/// Bir dönemin KDV mahsup sonucu.
/// </summary>
/// <param name="CalculatedVat">Ay içinde hesaplanan KDV (391 alacak bakiyesi).</param>
/// <param name="DeductibleVat">Ay içinde indirilecek KDV (191 borç bakiyesi).</param>
/// <param name="CarriedIn">Önceki aydan devreden KDV (190).</param>
/// <param name="Payable">Ödenecek KDV — 360'a aktarılan tutar.</param>
/// <param name="CarriedForward">Sonraki aya devreden KDV — 190'da kalan tutar.</param>
public sealed record VatSettlementResult(
    int Year, int Month, bool Posted,
    long CalculatedVat, long DeductibleVat, long CarriedIn,
    long Payable, long CarriedForward, string? Error = null)
{
    public bool Success => Error is null;

    /// <summary>İndirilebilir toplam: ayın indirilecek KDV'si + devreden.</summary>
    public long TotalDeductible => DeductibleVat + CarriedIn;

    public static VatSettlementResult Fail(int year, int month, string error) =>
        new(year, month, false, 0, 0, 0, 0, 0, error);
}

/// <summary>
/// Ay sonu KDV mahsuplaştırması.
///
/// <para><b>Neden gerekli:</b> 391 Hesaplanan KDV ile 191 İndirilecek KDV ay boyunca
/// birbirinden bağımsız birikiyordu; mahsup hiç yapılmıyordu. Sonuç: iki hesap da şişik
/// kalıyor, ödenecek KDV 360'a hiç düşmüyor ve <b>KDV beyannamesi defterden
/// üretilemiyor</b> — muhasebeci her ay elle fiş kesmek zorunda.</para>
///
/// <para>Mahsup üç adımdır: devreden KDV cari aya alınır, hesaplanan ile indirilecek
/// karşılaştırılır, kalan ya 360'a borç olarak ya da 190'a devir olarak yazılır.</para>
/// </summary>
public interface IVatSettlementService
{
    /// <summary>
    /// Dönemi mahsuplaştırır. <paramref name="post"/> false ise yalnızca hesaplar —
    /// beyanname öncesi tutarı görmek için.
    /// </summary>
    Task<VatSettlementResult> SettleAsync(
        int year, int month, bool post = true, CancellationToken ct = default);

    /// <summary>Dönemin mahsubu yapılmış mı.</summary>
    Task<bool> IsSettledAsync(int year, int month, CancellationToken ct = default);
}
