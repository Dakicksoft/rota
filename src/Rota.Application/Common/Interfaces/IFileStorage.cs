namespace Rota.Application.Common.Interfaces;

/// <summary>Depoya kaydedilen nesnenin sonucu.</summary>
public sealed record StoredObject(string Key, long Size, string Disk);

/// <summary>
/// Dosya içeriği depolama soyutlaması — yerel disk veya MinIO/S3. Meta veri <c>StoredFile</c>
/// entity'sinde, ham içerik burada. Uygulama katmanı bu arayüze bağlıdır; arka uç
/// yapılandırmayla (<c>FileStorage:Disk</c>) seçilir.
/// </summary>
public interface IFileStorage
{
    /// <summary>Aktif arka uç: <c>local</c> | <c>minio</c>.</summary>
    string Disk { get; }

    Task<StoredObject> SaveAsync(Stream content, string key, string contentType, CancellationToken cancellationToken = default);

    /// <summary>İçeriği okumak için akış açar; nesne yoksa <c>null</c>.</summary>
    Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken = default);

    Task DeleteAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Erişim URL'si — yerelde public yol, MinIO'da süreli imzalı (presigned) URL.</summary>
    /// <summary>
    /// İçeriğe doğrudan erişim adresi. Depo <b>kısa ömürlü imzalı</b> adres üretebiliyorsa
    /// (MinIO/S3) o döner; üretemiyorsa <c>null</c> ve çağıran kimlik doğrulamalı indirme
    /// ucunu kullanır.
    ///
    /// <para>Yerel disk bilerek <c>null</c> döndürür: public bir dosya yolu, izin
    /// denetimli indirme ucunu tamamen atlatır.</para>
    /// </summary>
    Task<string?> GetUrlAsync(string key, CancellationToken cancellationToken = default);
}
