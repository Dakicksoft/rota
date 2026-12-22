using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Fleets.DeleteFleet;

/// <summary>Silme sonucu: bulunamadı, engellendi ya da silindi.</summary>
public sealed record DeleteFleetResult(bool Found, bool Deleted, string? Error = null)
{
    public static readonly DeleteFleetResult NotFound = new(false, false);
    public static DeleteFleetResult Blocked(string error) => new(true, false, error);
    public static readonly DeleteFleetResult Ok = new(true, true);
}

public sealed record DeleteFleetCommand(Guid Id) : IRequest<DeleteFleetResult>;

/// <summary>
/// Filoyu siler.
///
/// <para>Filo yalnızca bir gruplama: ona operasyonel geçmiş bağlanmıyor, yalnızca üyelik
/// satırları (<c>FleetDriver</c>, <c>FleetVehicle</c>) ve alt filolar bakıyor. Silme de
/// yumuşak (<c>ISoftDelete</c>). Bu yüzden sürücü/araçtaki gibi geniş bir geçmiş engeli
/// gerekmiyor.</para>
///
/// <para>İki iş yine de yapılıyor. Üyelik satırları temizleniyor: kalsalardı sürücü hâlâ
/// bir filoya bağlı görünür ama filo hiçbir listede çıkmazdı. Alt filosu olan filo ise
/// silinmiyor — üstü gizlenen alt filolar ağaçta erişilemez hâle gelirdi.</para>
/// </summary>
internal sealed class DeleteFleetHandler(IApplicationDbContext db) : IRequestHandler<DeleteFleetCommand, DeleteFleetResult>
{
    public async ValueTask<DeleteFleetResult> Handle(DeleteFleetCommand request, CancellationToken cancellationToken)
    {
        var fleet = await db.Fleets.FirstOrDefaultAsync(f => f.Id == request.Id, cancellationToken);
        if (fleet is null)
            return DeleteFleetResult.NotFound;

        var id = request.Id;

        var altFilo = await db.Fleets.CountAsync(f => f.ParentFleetId == id, cancellationToken);
        if (altFilo > 0)
            return DeleteFleetResult.Blocked(
                $"Bu filonun {altFilo} alt filosu var, silinemez. Önce onları taşıyın ya da silin.");

        var surucuUyelikleri = await db.FleetDrivers.Where(f => f.FleetId == id).ToListAsync(cancellationToken);
        if (surucuUyelikleri.Count > 0)
            db.FleetDrivers.RemoveRange(surucuUyelikleri);

        var aracUyelikleri = await db.FleetVehicles.Where(f => f.FleetId == id).ToListAsync(cancellationToken);
        if (aracUyelikleri.Count > 0)
            db.FleetVehicles.RemoveRange(aracUyelikleri);

        db.Fleets.Remove(fleet);
        await db.SaveChangesAsync(cancellationToken);
        return DeleteFleetResult.Ok;
    }
}
