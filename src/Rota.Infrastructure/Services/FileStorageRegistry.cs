using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Configurations;

namespace Rota.Infrastructure.Services;

/// <summary>
/// Kayıtlı depoları disk adına göre çözer.
///
/// <para>Arka uçlar tembel çözülüyor: MinIO yapılandırılmamış bir kurulumda
/// <c>MinioFileStorage</c> hiç oluşturulmaz — yalnızca eski bir dosya "minio" diskinde
/// duruyorsa istenir.</para>
/// </summary>
public sealed class FileStorageRegistry(
    IServiceProvider services, IOptions<FileStorageSettings> options) : IFileStorageRegistry
{
    public IFileStorage Default => For(options.Value.Disk);

    public IFileStorage For(string disk) => disk?.ToLowerInvariant() switch
    {
        "local" => services.GetRequiredService<LocalFileStorage>(),
        "minio" => services.GetRequiredService<MinioFileStorage>(),
        _ => services.GetRequiredService<DatabaseFileStorage>(),
    };
}
