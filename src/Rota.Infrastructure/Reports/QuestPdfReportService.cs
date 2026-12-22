using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;

namespace Rota.Infrastructure.Reports;

/// <summary>
/// Tablo raporlarını PDF'e basar (QuestPDF).
///
/// <para><b>Lisans:</b> QuestPDF Community lisansı yıllık cirosu 1 milyon doların altındaki
/// şirketler için ücretsizdir. Eşiği aşan kullanımda ticari lisans gerekir; lisans tipi
/// uygulama açılışında <see cref="QuestPDF.Settings.License"/> ile belirtilir.</para>
/// </summary>
public sealed class QuestPdfReportService(IDateTime dateTime, ICompanyClock clock) : IPdfReportService
{
    /// <summary>Bu satır sayısını aşan raporda tabloya sığdırmak için yazı küçültülür.</summary>
    private const int DenseRowThreshold = 40;

    public byte[] Render(PdfTable table)
    {
        var dense = table.Rows.Count > DenseRowThreshold;
        var bodySize = dense ? 8 : 9;

        // Sütun sayısı arttıkça dikey sayfa yetmez; geniş tabloyu yatay basmak
        // satırların taşmasını engeller.
        var landscape = table.Columns.Count > 6;

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
                page.Margin(20);
                page.DefaultTextStyle(x => x.FontSize(bodySize).FontFamily(PdfFonts.Body));

                page.Header().Element(header => ComposeHeader(header, table));
                page.Content().PaddingVertical(8).Element(content => ComposeTable(content, table, dense));
                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();
    }

    private void ComposeHeader(IContainer container, PdfTable table) =>
        container.Column(column =>
        {
            column.Item().Text(table.Title).FontSize(14).SemiBold();

            if (!string.IsNullOrWhiteSpace(table.Subtitle))
                column.Item().Text(table.Subtitle).FontSize(9).FontColor(Colors.Grey.Darken1);

            column.Item().PaddingTop(4).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

    private static void ComposeTable(IContainer container, PdfTable table, bool dense)
    {
        if (table.Rows.Count == 0)
        {
            container.Text("Bu aralıkta kayıt yok.").FontColor(Colors.Grey.Darken1).Italic();
            return;
        }

        var padding = dense ? 2f : 4f;

        container.Table(grid =>
        {
            grid.ColumnsDefinition(columns =>
            {
                foreach (var _ in table.Columns) columns.RelativeColumn();
            });

            grid.Header(header =>
            {
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    var cell = header.Cell().Background(Colors.Grey.Lighten3).Padding(padding);

                    // Hizalama metinden ÖNCE ve dönen kaba yeniden atanarak uygulanır.
                    // Sırayı ters çevirmek (önce Text, sonra AlignRight) tek çocuklu bir kaba
                    // ikinci çocuk atamak demek ve QuestPDF bunu istisnayla reddediyor —
                    // sayısal sütunu olan her PDF bu yüzden üretilemiyordu.
                    if (IsRightAligned(table, i)) cell = cell.AlignRight();

                    cell.Text(table.Columns[i]).SemiBold();
                }

                header.Cell().ColumnSpan((uint)table.Columns.Count)
                    .LineHorizontal(1).LineColor(Colors.Grey.Medium);
            });

            foreach (var row in table.Rows)
            {
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    var value = i < row.Count ? row[i] : null;

                    var cell = grid.Cell()
                        .BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2)
                        .Padding(padding);

                    if (IsRightAligned(table, i)) cell = cell.AlignRight();
                    cell.Text(value ?? "—");
                }
            }
        });
    }

    private void ComposeFooter(IContainer container) =>
        container.Row(row =>
        {
            // Şirketin saati; sunucunun değil (konteynerde TZ yok, yani UTC).
            row.RelativeItem().Text($"Rota · {clock.Format(dateTime.Now, "dd.MM.yyyy HH:mm")}")
                .FontSize(8).FontColor(Colors.Grey.Darken1);

            row.ConstantItem(80).AlignRight().Text(text =>
            {
                text.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        });

    private static bool IsRightAligned(PdfTable table, int index) =>
        table.Alignments is { } alignments && index < alignments.Count && alignments[index];
}
