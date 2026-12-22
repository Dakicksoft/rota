// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

using System.Text;
using Rota.Application.Common.Contracts;
using Microsoft.Extensions.Logging;
using PDFtoImage;
using SkiaSharp;
using UglyToad.PdfPig;

namespace Rota.Infrastructure.Pdf;

/// <summary>
/// PDF sayfalarını görsel olarak render eder (görüntü-okuyan LLM için) ve metnini çıkarır.
///
/// <para><b>Neden gömülü görsel değil, tam sayfa render?</b> Taranmış izahnamelerin sayfaları
/// karışık kodlamada olabilir: kimi sayfa JPEG, kimi CCITT (fax) ya da JBIG2. Gömülü görselleri
/// tek tek çıkarmak bu kodlamaların bir kısmını kaçırır. Sayfayı PDFium (PDFtoImage) ile bütün
/// olarak render etmek her kodlamayı tek biçimde ele alır ve modele temiz bir sayfa görüntüsü verir.</para>
/// </summary>
public sealed class PdfPageImageExtractor(ILogger<PdfPageImageExtractor> log) : IPdfPageImageExtractor
{
    /// <summary>
    /// Render çözünürlüğü. 200 DPI, A4'te ~1650×2340 px verir — finansal tablolardaki yoğun/küçük
    /// sayıların görüntü modelince okunabilmesi için 150'den yükseltildi.
    /// </summary>
    private const int RenderDpi = 200;

    /// <summary>JPEG kalite (boyut/okunabilirlik dengesi).</summary>
    private const int JpegQuality = 80;

    public int GetPageCount(byte[] pdfBytes)
    {
        try
        {
            return Conversion.GetPageCount(pdfBytes);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "PDF sayfa sayısı okunamadı.");
            return 0;
        }
    }

    public IReadOnlyList<PdfPageImage> ExtractPageImages(byte[] pdfBytes, int fromPage, int toPage, int maxPages)
    {
        var result = new List<PdfPageImage>();
        int total;
        try
        {
            total = Conversion.GetPageCount(pdfBytes);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "PDF açılamadı; sayfa render edilemiyor.");
            return result;
        }

        var from = Math.Max(1, fromPage);
        var to = toPage <= 0 ? total : Math.Min(total, toPage);

        for (var i = from; i <= to && result.Count < maxPages; i++)
        {
            try
            {
                // page parametresi 0-tabanlı Index; DPI ile render.
                using var bitmap = Conversion.ToImage(pdfBytes, page: i - 1, options: new RenderOptions(Dpi: RenderDpi));
                using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
                result.Add(new PdfPageImage(data.ToArray(), "image/jpeg"));
            }
            catch (Exception ex)
            {
                // Tek sayfa render edilemezse diğerleri sürer.
                log.LogWarning(ex, "PDF sayfa {Page} render edilemedi.", i);
            }
        }

        return result;
    }

    public string ExtractText(byte[] pdfBytes, int fromPage, int toPage)
    {
        var sb = new StringBuilder();
        try
        {
            using var doc = PdfDocument.Open(pdfBytes);
            var total = doc.NumberOfPages;
            var from = Math.Max(1, fromPage);
            var to = toPage <= 0 ? total : Math.Min(total, toPage);

            for (var i = from; i <= to; i++)
                sb.AppendLine(doc.GetPage(i).Text);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "PDF metni çıkarılamadı.");
        }
        return sb.ToString();
    }
}
