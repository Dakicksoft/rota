namespace Rota.Infrastructure.Configurations;

/// <summary>Dosya depolama yapılandırması. <c>appsettings</c> içindeki <c>FileStorage</c> bölümü.</summary>
public sealed class FileStorageSettings
{
    public const string Key = "FileStorage";

    /// <summary><c>database</c> (varsayılan) | <c>local</c> (yerel disk) | <c>minio</c> (MinIO/S3).</summary>
    public string Disk { get; set; } = "database";

    /// <summary>
    /// Tek dosya için üst sınır. İçerik veritabanında tutulduğu için sınırsız yükleme
    /// hem sunucu belleğini hem veritabanını tek istekle doldurabilirdi. 25 MB, ekli
    /// belge (irsaliye taraması, POD fotoğrafı, sözleşme PDF'i) için bol.
    /// </summary>
    public long MaxUploadBytes { get; set; } = 25 * 1024 * 1024;

    /// <summary>Yerel disk kök dizini. Boşsa <c>{cwd}/files</c>. Bu dizin public sunulmaz.</summary>
    public string LocalRootPath { get; set; } = string.Empty;

    // ── MinIO / S3 ─────────────────────────────────────────────────────────────
    public string Endpoint { get; set; } = string.Empty;   // ör. "localhost:9000"
    public string AccessKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public string Bucket { get; set; } = "rota";
    public bool UseSsl { get; set; }
    public int SignedUrlExpirySeconds { get; set; } = 3600;
}
