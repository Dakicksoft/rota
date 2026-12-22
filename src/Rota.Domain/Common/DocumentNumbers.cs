namespace Rota.Domain.Common;

/// <summary>
/// Belge numarası biçimleri.
///
/// <para>Biçimler tek yerde: sıra numarasını üreten sayaç ile numarayı yazan kod
/// birbirinden ayrıldığı için, biçimin de ortak bir yerde durması gerekiyor. Aksi hâlde
/// aynı belge türü iki farklı yerde iki farklı biçimde üretilebilir ve mükerrer numara
/// kontrolü kâğıt üzerinde kalır.</para>
/// </summary>
public static class DocumentNumbers
{
    /// <summary>Yevmiye fişi — <c>YEV-00001</c>. Yıldan bağımsız, defter süreklidir.</summary>
    public static string Journal(long sequence) => $"YEV-{sequence:D5}";

    /// <summary>
    /// Satış faturası — <c>RTA2026000000001</c>. GİB e-belge numarası <b>16 karakterdir</b>
    /// (3 seri + 4 yıl + 9 sıra); daha kısa numarayla gönderilen belge şema kontrolünden
    /// döner ve hata ancak entegratör yanıtında görülür — yani fatura kesildikten sonra.
    /// </summary>
    /// <param name="series">Mükellefin GİB'e bildirdiği seri; verilmezse varsayılan.</param>
    public static string Invoice(int year, long sequence, string? series = null) =>
        GibDocumentNumber.Build(
            string.IsNullOrWhiteSpace(series) ? GibDocumentNumber.DefaultInvoiceSeries : series,
            year, sequence);

    /// <summary>Sabit kıymet — <c>SK-2026-0001</c>.</summary>
    public static string FixedAsset(int year, long sequence) => $"SK-{year}-{sequence:D4}";

    /// <summary>Yol avansı — <c>AVN-2026-0001</c>.</summary>
    public static string CashAdvance(int year, long sequence) => $"AVN-{year}-{sequence:D4}";

    /// <summary>Masraf fişi — <c>MSR-2026-0001</c>.</summary>
    public static string ExpenseClaim(int year, long sequence) => $"MSR-{year}-{sequence:D4}";

    /// <summary>Fiyat teklifi — <c>TKF-2026-0001</c>. Revizyonda numara korunur.</summary>
    public static string Quotation(int year, long sequence) => $"TKF-{year}-{sequence:D4}";

    /// <summary>Sözleşme — <c>SZL-2026-0001</c>.</summary>
    public static string Contract(int year, long sequence) => $"SZL-{year}-{sequence:D4}";

    /// <summary>Personel — <c>PRS-0001</c>. Yıldan bağımsız.</summary>
    public static string Employee(long sequence) => $"PRS-{sequence:D4}";

    /// <summary>Satın alma siparişi — <c>SAS-2026-0001</c>.</summary>
    public static string PurchaseOrder(int year, long sequence) => $"SAS-{year}-{sequence:D4}";

    /// <summary>Mal kabul — <c>MK-2026-0001</c>.</summary>
    public static string GoodsReceipt(int year, long sequence) => $"MK-{year}-{sequence:D4}";
}
