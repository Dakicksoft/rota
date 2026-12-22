using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.ServiceAreas.DeleteServiceArea;

/// <summary>Silme sonucu: bulunamadı, engellendi ya da silindi.</summary>
public sealed record DeleteServiceAreaResult(bool Found, bool Deleted, string? Error = null)
{
    public static readonly DeleteServiceAreaResult NotFound = new(false, false);
    public static DeleteServiceAreaResult Blocked(string error) => new(true, false, error);
    public static readonly DeleteServiceAreaResult Ok = new(true, true);
}

public sealed record DeleteServiceAreaCommand(Guid Id) : IRequest<DeleteServiceAreaResult>;

/// <summary>
/// Hizmet alanını siler (soft-delete). Şirket kapsamı query filter ile güvence altında.
///
/// <para>Alan silinince ona bakan kayıtlar da bölgesiz kalır. Alt bölge ve fiyat tanımı
/// engel: alt bölgeler üstü gizlenince erişilemez kalır, bölgeye bağlı fiyat tanımı ise
/// hangi coğrafyaya uygulandığı belirsiz bir fiyat üretir — sessizce yanlış ücretlendirme
/// demek.</para>
///
/// <para>Filo ataması engel değil, güncel bir bağ: silinirken çözülüyor. Aksi hâlde filo
/// var olmayan bir bölgede çalışıyor görünürdü.</para>
/// </summary>
internal sealed class DeleteServiceAreaHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteServiceAreaCommand, DeleteServiceAreaResult>
{
    public async ValueTask<DeleteServiceAreaResult> Handle(
        DeleteServiceAreaCommand request, CancellationToken cancellationToken)
    {
        var serviceArea = await db.ServiceAreas.FirstOrDefaultAsync(s => s.Id == request.Id, cancellationToken);
        if (serviceArea is null)
            return DeleteServiceAreaResult.NotFound;

        var id = request.Id;

        var altBolge = await db.Zones.CountAsync(z => z.ServiceAreaId == id, cancellationToken);
        if (altBolge > 0)
            return DeleteServiceAreaResult.Blocked(
                $"Bu alanın {altBolge} alt bölgesi var, silinemez. Önce onları silin.");

        var altAlan = await db.ServiceAreas.CountAsync(a => a.ParentId == id, cancellationToken);
        if (altAlan > 0)
            return DeleteServiceAreaResult.Blocked(
                $"Bu alanın {altAlan} alt alanı var, silinemez. Önce onları taşıyın ya da silin.");

        var fiyatTanimi = await db.ServiceRates.CountAsync(r => r.ServiceAreaId == id, cancellationToken);
        if (fiyatTanimi > 0)
            return DeleteServiceAreaResult.Blocked(
                $"Bu alana bağlı {fiyatTanimi} fiyat tanımı var, silinemez. "
                + "Kullanımdan kaldırmak için pasife alın.");

        // Güncel bağ: engellemek yerine çözülüyor.
        foreach (var fleet in await db.Fleets.Where(f => f.ServiceAreaId == id).ToListAsync(cancellationToken))
            fleet.Update(fleet.Name, fleet.Task, fleet.Color, null, fleet.ZoneId, fleet.VendorId, fleet.ParentFleetId);

        db.ServiceAreas.Remove(serviceArea);
        await db.SaveChangesAsync(cancellationToken);
        return DeleteServiceAreaResult.Ok;
    }
}
