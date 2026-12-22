using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Files.DeleteFile;

/// <summary>Dosyayı siler: entity soft-delete (audit için kalır), fiziksel içerik depodan kaldırılır.
/// Şirket kapsamı query filter ile güvence altında.</summary>
public sealed record DeleteFileCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteFileHandler(IApplicationDbContext db, IFileStorageRegistry storages)
    : IRequestHandler<DeleteFileCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFileCommand request, CancellationToken cancellationToken)
    {
        var file = await db.Files.FirstOrDefaultAsync(f => f.Id == request.Id, cancellationToken);
        if (file is null)
            return false;

        var key = file.StorageKey;
        var disk = file.Disk;

        db.Files.Remove(file);   // AuditableEntityInterceptor → soft-delete (Deleted set edilir)
        await db.SaveChangesAsync(cancellationToken);

        // Dosyanın yazıldığı depodan silinir; aktif depodan silmek yerelde kalan
        // içeriği yetim bırakırdı.
        await storages.For(disk).DeleteAsync(key, cancellationToken);
        return true;
    }
}
