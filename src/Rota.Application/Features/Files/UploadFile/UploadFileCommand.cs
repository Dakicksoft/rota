using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Files.UploadFile;

/// <summary>Bir dosya yükler: içeriği depoya yazar, meta verisini <c>StoredFile</c> olarak kaydeder.</summary>
public sealed record UploadFileCommand(Stream Content, string FileName, string ContentType, long Size, string? Type)
    : IRequest<FileDto>;

internal sealed class UploadFileHandler(IApplicationDbContext db, IFileStorage storage, ICurrentUserAccessor currentUser)
    : IRequestHandler<UploadFileCommand, FileDto>
{
    public async ValueTask<FileDto> Handle(UploadFileCommand request, CancellationToken cancellationToken)
    {
        var companyId = currentUser.CompanyId ?? throw new InvalidOperationException("Aktif şirket bulunamadı.");

        // Depolama anahtarı taze bir uuid'den türetilir (dosya adından DEĞİL) → path-injection yok.
        var extension = Path.GetExtension(request.FileName);
        var key = $"{companyId:N}/{Guid.CreateVersion7():N}{extension}";

        var stored = await storage.SaveAsync(request.Content, key, request.ContentType, cancellationToken);

        var file = StoredFile.Create(
            request.FileName, request.ContentType, stored.Size, stored.Key, stored.Disk, request.Type ?? "attachment");

        try
        {
            db.Files.Add(file);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Depolama ile DB atomik değil → DB başarısızsa yetim içeriği en iyi çabayla temizle.
            await storage.DeleteAsync(stored.Key, CancellationToken.None);
            throw;
        }

        var url = await storage.GetUrlAsync(stored.Key, cancellationToken)
                  ?? FileDto.DownloadRoute(file.Id);
        return new FileDto(file.Id, file.OriginalName, file.ContentType, file.Size, file.Type, url, file.Caption, file.Created);
    }
}
