using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Configurations;
using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel.Args;
using Minio.Exceptions;

namespace Rota.Infrastructure.Services;

/// <summary>
/// Dosyaları MinIO/S3'te tutar. İndirme URL'leri süreli imzalı (presigned). Prod arka ucu —
/// <c>FileStorage:Disk = minio</c> ile seçilir. (Canlı doğrulama MinIO çalışırken yapılmalı.)
/// </summary>
public sealed class MinioFileStorage : IFileStorage
{
    private readonly IMinioClient _client;
    private readonly FileStorageSettings _settings;
    private readonly SemaphoreSlim _ensureLock = new(1, 1);
    private volatile bool _bucketEnsured;

    public MinioFileStorage(IOptions<FileStorageSettings> options)
    {
        _settings = options.Value;
        _client = new MinioClient()
            .WithEndpoint(_settings.Endpoint)
            .WithCredentials(_settings.AccessKey, _settings.SecretKey)
            .WithSSL(_settings.UseSsl)
            .Build();
    }

    public string Disk => "minio";

    public async Task<StoredObject> SaveAsync(Stream content, string key, string contentType, CancellationToken cancellationToken = default)
    {
        await EnsureBucketAsync(cancellationToken);

        // MinIO nesne boyutunu bilmek ister; akış arama desteklemiyorsa belleğe al.
        var upload = content.CanSeek ? content : await BufferAsync(content, cancellationToken);
        var size = upload.Length;

        await _client.PutObjectAsync(new PutObjectArgs()
            .WithBucket(_settings.Bucket)
            .WithObject(key)
            .WithStreamData(upload)
            .WithObjectSize(size)
            .WithContentType(contentType), cancellationToken);

        return new StoredObject(key, size, Disk);
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken = default)
    {
        var buffer = new MemoryStream();
        try
        {
            await _client.GetObjectAsync(new GetObjectArgs()
                .WithBucket(_settings.Bucket)
                .WithObject(key)
                .WithCallbackStream(async (stream, ct) => await stream.CopyToAsync(buffer, ct)), cancellationToken);
        }
        catch (ObjectNotFoundException)
        {
            await buffer.DisposeAsync();
            return null;
        }

        buffer.Position = 0;
        return buffer;
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default) =>
        _client.RemoveObjectAsync(new RemoveObjectArgs()
            .WithBucket(_settings.Bucket)
            .WithObject(key), cancellationToken);

    /// <summary>Kısa ömürlü imzalı adres; süresi <c>SignedUrlExpirySeconds</c> ile sınırlı.</summary>
    public async Task<string?> GetUrlAsync(string key, CancellationToken cancellationToken = default) =>
        await
        _client.PresignedGetObjectAsync(new PresignedGetObjectArgs()
            .WithBucket(_settings.Bucket)
            .WithObject(key)
            .WithExpiry(_settings.SignedUrlExpirySeconds));

    private async Task EnsureBucketAsync(CancellationToken cancellationToken)
    {
        if (_bucketEnsured) return;
        await _ensureLock.WaitAsync(cancellationToken);
        try
        {
            if (_bucketEnsured) return;
            var exists = await _client.BucketExistsAsync(
                new BucketExistsArgs().WithBucket(_settings.Bucket), cancellationToken);
            if (!exists)
                await _client.MakeBucketAsync(new MakeBucketArgs().WithBucket(_settings.Bucket), cancellationToken);
            _bucketEnsured = true;
        }
        finally
        {
            _ensureLock.Release();
        }
    }

    private static async Task<MemoryStream> BufferAsync(Stream content, CancellationToken cancellationToken)
    {
        var ms = new MemoryStream();
        await content.CopyToAsync(ms, cancellationToken);
        ms.Position = 0;
        return ms;
    }
}
