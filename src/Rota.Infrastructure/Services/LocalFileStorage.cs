using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Configurations;
using Microsoft.Extensions.Options;

namespace Rota.Infrastructure.Services;

/// <summary>
/// Dosyaları yerel diskte <c>files/{key}</c> altında tutar. <b>Public olarak sunulmaz:</b>
/// içerik yalnızca kimlik doğrulamalı indirme ucundan okunur. Geliştirme varsayılanı.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    private readonly string _root;
    private readonly string _rootWithSep;

    public LocalFileStorage(IOptions<FileStorageSettings> options)
    {
        _root = string.IsNullOrWhiteSpace(options.Value.LocalRootPath)
            ? Path.Combine(Directory.GetCurrentDirectory(), "files")
            : options.Value.LocalRootPath;
        _rootWithSep = _root.EndsWith(Path.DirectorySeparatorChar) ? _root : _root + Path.DirectorySeparatorChar;
    }

    public string Disk => "local";

    public async Task<StoredObject> SaveAsync(Stream content, string key, string contentType, CancellationToken cancellationToken = default)
    {
        var path = ResolvePath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        await content.CopyToAsync(fs, cancellationToken);
        return new StoredObject(key, fs.Length, Disk);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = ResolvePath(key);
        Stream? stream = File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
            : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = ResolvePath(key);
        if (File.Exists(path))
            File.Delete(path);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Yerel diskte doğrudan adres yoktur. Public bir yol döndürmek, izin denetimli
    /// indirme ucunu atlatan bir arka kapı açardı.
    /// </summary>
    public Task<string?> GetUrlAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(null);

    private string ResolvePath(string key)
    {
        // Path traversal savunması: normalize et ve kökün altında kalmayı zorunlu kıl.
        var full = Path.GetFullPath(Path.Combine(_root, key));
        if (!full.StartsWith(_rootWithSep, StringComparison.Ordinal))
            throw new InvalidOperationException("Geçersiz depolama anahtarı.");
        return full;
    }
}
