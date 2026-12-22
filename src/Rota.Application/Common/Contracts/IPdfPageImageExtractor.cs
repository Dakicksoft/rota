// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

namespace Rota.Application.Common.Contracts;

/// <summary>
/// Bir PDF'in sayfalarından baskın (en büyük) sayfa görselini ve/veya metnini çıkarır.
///
/// <para><b>Neden görsel?</b> SPK izahnameleri çoğunlukla taranmış belgelerdir: her sayfa tek bir
/// tam-sayfa JPEG olarak gömülüdür ve çıkarılabilir bir metin katmanı yoktur. Bu durumda sayfa
/// görselleri görüntü-okuyan (vision) bir LLM'e verilir. Belge gerçek metin içeriyorsa (nadiren)
/// metin yolu kullanılabilir.</para>
/// </summary>
public interface IPdfPageImageExtractor
{
    /// <summary>
    /// Sayfa aralığındaki (1-tabanlı) her sayfadan en büyük raster görseli döner. Küçük görseller
    /// (damga, logo, QR) elenir. En fazla <paramref name="maxPages"/> görsel döner. Taranmış olmayan
    /// (metin) PDF'lerde uygun görsel bulunmazsa boş liste döner.
    /// </summary>
    IReadOnlyList<PdfPageImage> ExtractPageImages(byte[] pdfBytes, int fromPage, int toPage, int maxPages);

    /// <summary>Sayfa aralığındaki gömülü metni birleştirip döner (metin tabanlı PDF'ler için).</summary>
    string ExtractText(byte[] pdfBytes, int fromPage, int toPage);

    /// <summary>PDF'in toplam sayfa sayısı. Geçersiz PDF'te 0.</summary>
    int GetPageCount(byte[] pdfBytes);
}

/// <summary>Bir sayfadan çıkarılan görsel: ham baytlar + MIME türü (vision isteğinde data URI için).</summary>
public sealed record PdfPageImage(byte[] Bytes, string MimeType);
