namespace Rota.Domain.Ledger;

/// <summary>Bildirim türü.</summary>
public enum BaBsKind
{
    /// <summary>Form Ba — mal ve hizmet <b>alımları</b>.</summary>
    Purchases = 0,

    /// <summary>Form Bs — mal ve hizmet <b>satışları</b>.</summary>
    Sales = 1,
}

/// <summary>
/// Bildirime aday tek belge.
/// </summary>
/// <param name="TaxNumber">Karşı tarafın VKN/TCKN'si; yoksa belge bildirime giremez.</param>
/// <param name="NetAmount">KDV hariç tutar (kuruş) — bildirim KDV'siz tutarla verilir.</param>
/// <param name="IsElectronic">e-Fatura/e-Arşiv olarak düzenlenmiş mi.</param>
public sealed record BaBsDocument(
    string? TaxNumber, string PartyName, string DocumentNo, DateOnly IssueDate,
    long NetAmount, bool IsElectronic);

/// <summary>Bildirimde yer alan tek satır — cari bazında toplanmış.</summary>
public sealed record BaBsLine(
    string TaxNumber, string PartyName, int DocumentCount, long TotalAmount);

/// <summary>
/// Bir dönemin Ba ya da Bs bildirimi.
/// </summary>
/// <param name="BelowThreshold">Haddin altında kaldığı için bildirime girmeyen cari sayısı.</param>
/// <param name="Excluded">e-Belge olduğu için çıkarılan belge sayısı.</param>
/// <param name="MissingTaxNumber">Vergi numarası olmadığı için bildirilemeyen cariler.</param>
public sealed record BaBsSection(
    BaBsKind Kind, int Year, int Month, long Threshold,
    IReadOnlyList<BaBsLine> Lines, int BelowThreshold, int Excluded,
    IReadOnlyList<string> MissingTaxNumber)
{
    public long Total => Lines.Sum(l => l.TotalAmount);
    public int DocumentCount => Lines.Sum(l => l.DocumentCount);
}

/// <summary>
/// Form Ba/Bs üretimi — saf, yan-etkisiz.
///
/// <para><b>Haddin nasıl uygulandığı önemli:</b> eşik tek belgeye değil, bir carinin o
/// aydaki <b>toplamına</b> bakar. 3.000 TL'lik iki fatura ayrı ayrı haddin altındadır ama
/// toplamı 6.000 TL olduğu için bildirime girer. Belge bazında süzmek eksik bildirim
/// üretir.</para>
///
/// <para><b>e-Belge istisnası:</b> 1 Temmuz 2021'den itibaren e-Fatura/e-Arşiv olarak
/// düzenlenen belgeler Ba/Bs bildirimine dahil edilmez (523 Sıra No.lu VUK Genel Tebliği).
/// İstisna ve had değişebildiği için ikisi de dışarıdan verilir; yürürlükteki değerler
/// mali müşavire teyit ettirilmelidir.</para>
/// </summary>
public static class BaBsForm
{
    /// <summary>Yaygın uygulanan had (kuruş) — 5.000 TL, KDV hariç.</summary>
    public const long DefaultThreshold = 5_000_00;

    /// <summary>
    /// Belgeleri cari bazında toplar ve haddi geçenleri bildirime alır.
    /// </summary>
    /// <param name="documents">Dönemin belgeleri.</param>
    /// <param name="threshold">Cari başına aylık had (kuruş).</param>
    /// <param name="excludeElectronic">e-Belgeler bildirimden çıkarılsın mı.</param>
    public static BaBsSection Build(
        BaBsKind kind, int year, int month, IReadOnlyList<BaBsDocument> documents,
        long threshold = DefaultThreshold, bool excludeElectronic = true)
    {
        var period = documents
            .Where(d => d.IssueDate.Year == year && d.IssueDate.Month == month)
            .ToList();

        var electronic = excludeElectronic ? period.Count(d => d.IsElectronic) : 0;
        var candidates = excludeElectronic ? period.Where(d => !d.IsElectronic).ToList() : period;

        // Vergi numarası olmayan cari bildirilemez; sessizce düşürmek eksik beyan demektir.
        var missing = candidates
            .Where(d => string.IsNullOrWhiteSpace(d.TaxNumber))
            .Select(d => d.PartyName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        var grouped = candidates
            .Where(d => !string.IsNullOrWhiteSpace(d.TaxNumber))
            .GroupBy(d => d.TaxNumber!, StringComparer.Ordinal)
            .Select(g => new BaBsLine(
                g.Key,
                // Aynı vergi numarası farklı yazımlarla gelebilir; en sık geçen ad kullanılır.
                g.GroupBy(d => d.PartyName, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(n => n.Count()).First().Key,
                g.Count(),
                g.Sum(d => d.NetAmount)))
            .ToList();

        var included = grouped
            .Where(l => l.TotalAmount >= threshold)
            .OrderByDescending(l => l.TotalAmount)
            .ToList();

        return new BaBsSection(
            kind, year, month, threshold, included,
            grouped.Count - included.Count, electronic, missing);
    }

    public static string Label(BaBsKind kind) => kind switch
    {
        BaBsKind.Purchases => "Form Ba (alımlar)",
        BaBsKind.Sales => "Form Bs (satışlar)",
        _ => kind.ToString(),
    };

    /// <summary>
    /// Bildirimin verilmesi gereken son gün: takip eden ayın son günü. Ayın uzunluğu
    /// değiştiği için sabit bir gün yazılamaz.
    /// </summary>
    public static DateOnly DueDate(int year, int month)
    {
        var next = month == 12 ? new DateOnly(year + 1, 1, 1) : new DateOnly(year, month + 1, 1);
        return next.AddMonths(1).AddDays(-1);
    }
}
