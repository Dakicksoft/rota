using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Infrastructure.Configurations;

namespace Rota.Infrastructure.Services;

/// <summary>
/// Dosya içeriğini PostgreSQL'de <c>file_uploads</c> tablosunda tutar.
///
/// <para><b>Neden varsayılan bu:</b> içerik diskte ya da nesne deposunda dururken yedek
/// iki ayrı yerden alınmak zorundaydı; veritabanı yedeği tek başına eksik oluyor, kurtarma
/// sırasında meta veri ile içerik ayrışabiliyordu. İçerik aynı işlem sınırında yazılınca
/// bu ikilik ortadan kalkıyor — dosya kaydı varsa içeriği de vardır.</para>
///
/// <para><b>Sınırı:</b> bu tercih ekli belge boyutu makul kaldığı sürece doğrudur.
/// <see cref="FileStorageSettings.MaxUploadBytes"/> üst sınırı bunu zorunlu kılıyor;
/// büyük medya arşivi gerekirse <c>minio</c> arka ucu yerinde duruyor.</para>
/// </summary>
public sealed class DatabaseFileStorage(
    IApplicationDbContext db, IOptions<FileStorageSettings> options) : IFileStorage
{
    public string Disk => "database";

    public async Task<StoredObject> SaveAsync(
        Stream content, string key, string contentType, CancellationToken cancellationToken = default)
    {
        var bytes = await ReadCappedAsync(content, options.Value.MaxUploadBytes, cancellationToken);

        // Aynı anahtar yeniden yazılırsa içerik güncellenir; yükleme anahtarı taze uuid
        // olduğu için pratikte yalnızca yeniden deneme yolunda oluşur.
        var existing = await db.FileUploads.FirstOrDefaultAsync(u => u.StorageKey == key, cancellationToken);
        if (existing is not null) db.FileUploads.Remove(existing);

        db.FileUploads.Add(FileUpload.Create(key, contentType, bytes));
        await db.SaveChangesAsync(cancellationToken);

        return new StoredObject(key, bytes.LongLength, Disk);
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken = default)
    {
        var content = await db.FileUploads.AsNoTracking()
            .Where(u => u.StorageKey == key)
            .Select(u => u.Content)
            .FirstOrDefaultAsync(cancellationToken);

        return content is null ? null : new MemoryStream(content, writable: false);
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        var upload = await db.FileUploads.FirstOrDefaultAsync(u => u.StorageKey == key, cancellationToken);
        if (upload is null) return;

        db.FileUploads.Remove(upload);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Veritabanı içeriği için doğrudan adres yok — indirme her zaman izin denetimli
    /// uçtan geçer.
    /// </summary>
    public Task<string?> GetUrlAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(null);

    /// <summary>
    /// Akışı belleğe alır ama sınırı aşarsa okumayı keser. Sınırsız okumak, tek bir
    /// isteğin hem sunucu belleğini hem veritabanını doldurmasına izin verirdi;
    /// <c>Content-Length</c>'e güvenmek ise istemcinin yalanına güvenmek olurdu.
    /// </summary>
    private static async Task<byte[]> ReadCappedAsync(Stream content, long limit, CancellationToken ct)
    {
        using var buffer = new MemoryStream();

        var chunk = new byte[81920];
        int read;

        while ((read = await content.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > limit)
                throw new InvalidOperationException(
                    $"Dosya boyutu sınırı aşıldı ({limit / (1024 * 1024)} MB).");

            await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
        }

        return buffer.ToArray();
    }
}
