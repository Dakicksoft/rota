using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Yüklenen dosyanın <b>içeriği</b> — veritabanında.
///
/// <para><b>Neden diskte değil:</b> içerik dosya sisteminde ya da nesne deposunda tutulunca
/// yedek, geri yükleme ve taşıma iki ayrı yerden yürütülmek zorunda kalır; veritabanı
/// yedeği tek başına eksik olur. Ekli belge sayısı bu iş için sınırlıdır (irsaliye, POD,
/// sözleşme, masraf fişi) ve tek bir <c>pg_dump</c> ile taşınabilir olması, blob'ları ayrı
/// tutmanın getireceği ölçeklenmeden daha değerli.</para>
///
/// <para><b>Neden meta veriden ayrı tablo:</b> <see cref="StoredFile"/> listelenir,
/// süzülür, sayılır. İçerik aynı satırda dursaydı her liste sorgusu megabaytları da
/// çekerdi. Ayrı tabloda içerik yalnızca indirme anında okunur.</para>
/// </summary>
public sealed class FileUpload : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    /// <summary>Depolama anahtarı — <see cref="StoredFile.StorageKey"/> ile birebir eşleşir.</summary>
    public string StorageKey { get; private set; } = null!;

    public string ContentType { get; private set; } = null!;

    /// <summary>Ham içerik (<c>bytea</c>).</summary>
    public byte[] Content { get; private set; } = null!;

    /// <summary>Bayt cinsinden boyut; <c>Content.Length</c> ile aynı, sorguda okunabilsin diye ayrı.</summary>
    public long Size { get; private set; }

    private FileUpload() { }

    public static FileUpload Create(string storageKey, string contentType, byte[] content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentNullException.ThrowIfNull(content);

        return new FileUpload
        {
            StorageKey = storageKey,
            ContentType = contentType.Trim(),
            Content = content,
            Size = content.LongLength,
        };
    }
}
