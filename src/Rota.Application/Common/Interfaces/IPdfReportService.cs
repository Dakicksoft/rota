namespace Rota.Application.Common.Interfaces;

/// <summary>
/// PDF'e basılacak tablo. Rapor içeriği burada biçimden bağımsız durur; aynı veri
/// Excel'e de PDF'e de aynı yerden gider.
/// </summary>
/// <param name="Columns">Sütun başlıkları.</param>
/// <param name="Rows">Satırlar; hücre sayısı sütun sayısıyla aynı olmalı.</param>
/// <param name="Alignments">
/// Sütun hizaları. <c>true</c> sağa yaslar — sayı sütunları sola yaslanınca tablo okunmaz.
/// </param>
public sealed record PdfTable(
    string Title,
    string? Subtitle,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string?>> Rows,
    IReadOnlyList<bool>? Alignments = null);

/// <summary>
/// Tablo raporlarını PDF'e basar. Excel muhasebenin, PDF müşteriye gönderilecek
/// belgenin biçimidir; ikisi de aynı veriden üretilir.
/// </summary>
public interface IPdfReportService
{
    byte[] Render(PdfTable table);
}
