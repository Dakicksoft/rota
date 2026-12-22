namespace Rota.Domain.Common;

/// <summary>
/// İzin verilen yükleme türleri ve uzantıdan içerik türü çözümü.
///
/// <para><b>Neden istemcinin bildirdiği türe güvenilmiyor:</b> <c>Content-Type</c> başlığını
/// istemci yazar. Tarayıcıya <c>text/html</c> olarak sunulan bir yükleme, uygulamanın kendi
/// alan adı üzerinden script çalıştırmanın en kısa yoludur. Tür burada <b>uzantıdan</b>
/// belirlenir ve liste dışındaki uzantı hiç kabul edilmez.</para>
///
/// <para>Liste bilinçli olarak dar: ekli belge, taranmış evrak ve saha fotoğrafı. Yeni bir
/// tür gerektiğinde eklemek bir satır; her türü açmanın bedeli ise geri alınamaz.</para>
/// </summary>
public static class UploadContentTypes
{
    private static readonly Dictionary<string, string> ByExtension =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = "application/pdf",
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".webp"] = "image/webp",
            [".heic"] = "image/heic",
            [".gif"] = "image/gif",
            [".txt"] = "text/plain",
            [".csv"] = "text/csv",
            [".xml"] = "application/xml",
            [".xls"] = "application/vnd.ms-excel",
            [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            [".doc"] = "application/msword",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            [".zip"] = "application/zip",
        };

    /// <summary>Dosya seçicide gösterilecek uzantılar.</summary>
    public static IReadOnlyCollection<string> AllowedExtensions => ByExtension.Keys;

    /// <summary>
    /// Uzantıdan içerik türünü çözer; uzantı listede yoksa <c>null</c> — çağıran yüklemeyi
    /// reddetmeli.
    /// </summary>
    public static string? Resolve(string fileName)
    {
        var extension = Path.GetExtension(fileName);

        return string.IsNullOrEmpty(extension)
            ? null
            : ByExtension.GetValueOrDefault(extension);
    }
}
