using System.Globalization;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;
using Rota.Application.Features.Reports;

namespace Rota.Application.Features.Reporting;

/// <summary>
/// Yapay zekâ ile üretilen raporu Excel ya da PDF olarak indirir.
///
/// <para><b>Neden aynı tariften:</b> dosya, ekranda görünen sonucun istemciden geri
/// gönderilmesiyle değil, tarifin sunucuda yeniden çalıştırılmasıyla üretiliyor. Aksi hâlde
/// istemciden gelen satırlara güvenmek gerekirdi ve indirilen dosya, kullanıcının görmeye
/// yetkili olmadığı veriyi taşıyabilirdi.</para>
///
/// <para><b>Ölçek dosyada uygulanır:</b> kuruş TL'ye, binde adede, metre kilometreye,
/// saniye saate çevrilir. Excel'e ham kuruş yazmak, tabloyu açan muhasebecinin her sütunu
/// elle bölmesi demekti.</para>
/// </summary>
public sealed record ExportAiReportQuery(string SpecJson, ReportFormat Format = ReportFormat.Excel)
    : IRequest<ReportFile?>;

internal sealed class ExportAiReportHandler(
    IReportEngine engine, IExcelService excel, IPdfReportService pdf, ICompanyClock clock, IDateTime dateTime)
    : IRequestHandler<ExportAiReportQuery, ReportFile?>
{
    public async ValueTask<ReportFile?> Handle(ExportAiReportQuery request, CancellationToken cancellationToken)
    {
        var spec = ReportSpecJson.Deserialize(request.SpecJson);
        if (spec is null) return null;

        var result = await engine.RunAsync(spec, cancellationToken);
        if (!result.Success) return null;

        var columns = UniqueHeaders(result);
        var stem = $"rapor_{result.Dataset}_{clock.ToCompanyTime(dateTime.Now):yyyyMMdd_HHmm}";

        return request.Format == ReportFormat.Pdf
            ? new ReportFile(RenderPdf(result, columns), $"{stem}.pdf", ReportFile.PdfContentType)
            : new ReportFile(await RenderExcelAsync(result, columns), $"{stem}.xlsx", ReportFile.ExcelContentType);
    }

    /// <summary>
    /// Sütun başlıkları. Aynı etiket iki kez geçerse ayırt edilir — Excel dışa aktarımı
    /// başlıkları sözlük anahtarı olarak kullanıyor ve tekrar eden anahtar kaydı düşürürdü.
    /// </summary>
    private static List<string> UniqueHeaders(ReportResult result)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var headers = new List<string>(result.SafeColumns.Count);

        foreach (var column in result.SafeColumns)
        {
            var header = Header(column);
            if (seen.TryGetValue(header, out var count))
            {
                seen[header] = count + 1;
                header = $"{header} ({count + 1})";
            }
            else
            {
                seen[header] = 1;
            }

            headers.Add(header);
        }

        return headers;
    }

    private static string Header(ReportColumn column) => column.Kind switch
    {
        ReportValueKind.Money => $"{column.Label} (₺)",
        ReportValueKind.Distance => $"{column.Label} (km)",
        ReportValueKind.Duration => $"{column.Label} (saat)",
        _ => column.Label,
    };

    private Task<byte[]> RenderExcelAsync(ReportResult result, List<string> headers)
    {
        // Hücreler ham tipiyle gider: sayı sayı, tarih tarih kalsın diye metne çevrilmiyor.
        var mappers = headers
            .Select((header, index) => (header, index))
            .ToDictionary(
                x => x.header,
                x => new Func<IReadOnlyList<object?>, object?>(
                    row => Scale(row[x.index], result.SafeColumns[x.index].Kind)));

        return excel.ExportAsync(result.SafeRows, mappers, "Rapor");
    }

    private byte[] RenderPdf(ReportResult result, List<string> headers)
    {
        var rows = result.SafeRows
            .Select(row => (IReadOnlyList<string?>)row
                .Select((value, index) => Format(value, result.SafeColumns[index].Kind))
                .ToList())
            .ToList();

        var subtitle = string.Join(" · ", new[]
        {
            result.RangeLabel,
            $"{result.SafeRows.Count} satır",
            result.Truncated ? "sonuç sınırlandı" : null,
        }.Where(part => !string.IsNullOrWhiteSpace(part)));

        var alignments = result.SafeColumns.Select(c => c.IsMeasure).ToList();

        return pdf.Render(new PdfTable(result.Title, subtitle, headers, rows, alignments));
    }

    /// <summary>Depolama ölçeğinden gösterim ölçeğine.</summary>
    private object? Scale(object? value, ReportValueKind kind)
    {
        if (value is DateTime instant)
            // Zaman ekseni değerleri kırılım sırasında zaten şirket saatine hizalandı;
            // burada yeniden çevirmek bir kutu kaydırırdı.
            return instant.Date;

        if (value is not decimal number) return value;

        return kind switch
        {
            ReportValueKind.Money => Math.Round(number / 100m, 2),
            ReportValueKind.Quantity => Math.Round(number / 1000m, 3),
            ReportValueKind.Distance => Math.Round(number / 1000m, 1),
            ReportValueKind.Duration => Math.Round(number / 3600m, 2),
            _ => number,
        };
    }

    private string? Format(object? value, ReportValueKind kind) => Scale(value, kind) switch
    {
        null => null,
        DateTime date => date.ToString("dd.MM.yyyy", Turkish),
        decimal number => number.ToString(kind == ReportValueKind.Number ? "N0" : "N2", Turkish),
        var other => other.ToString(),
    };

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
}
