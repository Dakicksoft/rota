using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Files.GetFiles;

/// <summary>Aktif şirketin dosyaları (opsiyonel türe göre). Silinenler global filter ile hariç.</summary>
public sealed record GetFilesQuery(string? Type = null) : IRequest<IReadOnlyList<FileDto>>;

internal sealed class GetFilesHandler(IApplicationDbContext db, IFileStorage storage)
    : IRequestHandler<GetFilesQuery, IReadOnlyList<FileDto>>
{
    public async ValueTask<IReadOnlyList<FileDto>> Handle(GetFilesQuery request, CancellationToken cancellationToken)
    {
        var query = db.Files.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.Type))
        {
            var type = request.Type.Trim().ToLowerInvariant();
            query = query.Where(f => f.Type == type);
        }

        var files = await query
            .OrderByDescending(f => f.Created)
            .Select(f => new { f.Id, f.OriginalName, f.ContentType, f.Size, f.Type, f.StorageKey, f.Caption, f.Created })
            .ToListAsync(cancellationToken);

        var result = new List<FileDto>(files.Count);
        foreach (var f in files)
        {
            // İmzalı adres üretilemiyorsa (yerel disk) kimlik doğrulamalı indirme ucu.
            var url = await storage.GetUrlAsync(f.StorageKey, cancellationToken)
                      ?? FileDto.DownloadRoute(f.Id);

            result.Add(new FileDto(f.Id, f.OriginalName, f.ContentType, f.Size, f.Type, url, f.Caption, f.Created));
        }

        return result;
    }
}
