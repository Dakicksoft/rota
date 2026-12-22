using QuestPDF.Helpers;

namespace Rota.Infrastructure.Reports;

/// <summary>
/// PDF belgelerinin yazı tipi — tek kaynak.
///
/// <para>Eskiden Calibri isteniyordu. Calibri bir Windows fontu: Linux sunucularda ve
/// konteynerlerde hiç yok, QuestPDF de onu sessizce başka bir fontla değiştiriyordu; yani
/// belge geliştiricinin makinesinde başka, sunucuda başka görünüyordu. QuestPDF 2026.9'dan
/// itibaren sistem fontlarına hiç bakılmıyor ve bulunamayan font belge üretimini
/// durduruyor; Calibri isteyen her rapor hata veriyordu.</para>
///
/// <para>Lato QuestPDF paketinin içinde geliyor: kurulum ya da dosya gerektirmiyor, her
/// ortamda aynı. Türkçe karakterleri (ç ğ ı İ ö ş ü) kapsıyor.</para>
/// </summary>
internal static class PdfFonts
{
    public const string Body = Fonts.Lato;
}
