using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Yüklenmiş bir dosyanın meta verisi (Fleetbase <c>File</c> karşılığı). İçerik depoda (yerel disk /
/// MinIO) tutulur; bu entity yalnızca meta veriyi + depolama anahtarını izler. Şirkete bağlıdır.
/// C#'ın <c>System.IO.File</c> tipiyle çakışmamak için <b>StoredFile</b> adı kullanılır.
/// </summary>
public sealed class StoredFile : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    /// <summary>Kullanıcının yüklediği özgün dosya adı.</summary>
    public string OriginalName { get; private set; } = null!;
    public string ContentType { get; private set; } = null!;
    public long Size { get; private set; }

    /// <summary>Depodaki anahtar/yol (ör. <c>{companyId}/{uuid}.png</c>).</summary>
    public string StorageKey { get; private set; } = null!;

    /// <summary>Depolama arka ucu: <c>local</c> | <c>minio</c>.</summary>
    public string Disk { get; private set; } = null!;

    /// <summary>Amaç/kategori: <c>attachment</c>, <c>avatar</c>, <c>logo</c>, <c>proof</c>, <c>document</c>…</summary>
    public string Type { get; private set; } = null!;

    public string? Caption { get; private set; }

    private StoredFile() { }

    public static StoredFile Create(
        string originalName, string contentType, long size, string storageKey, string disk,
        string type = "attachment", string? caption = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(originalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(disk);
        ArgumentOutOfRangeException.ThrowIfNegative(size);

        return new StoredFile
        {
            OriginalName = originalName.Trim(),
            ContentType = contentType.Trim(),
            Size = size,
            StorageKey = storageKey,
            Disk = disk,
            Type = string.IsNullOrWhiteSpace(type) ? "attachment" : type.Trim().ToLowerInvariant(),
            Caption = caption?.Trim(),
        };
    }

    public void UpdateCaption(string? caption) => Caption = caption?.Trim();
}
