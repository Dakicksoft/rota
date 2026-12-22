using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Manifests.GetManifest;

public sealed record GetManifestQuery(Guid Id) : IRequest<ManifestDetailDto?>;

internal sealed class GetManifestHandler(IApplicationDbContext db) : IRequestHandler<GetManifestQuery, ManifestDetailDto?>
{
    public async ValueTask<ManifestDetailDto?> Handle(GetManifestQuery request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.AsNoTracking()
            .Where(m => m.Id == request.Id)
            .Select(ManifestProjections.ToDto)
            .FirstOrDefaultAsync(cancellationToken);
        if (manifest is null)
            return null;

        // Adres adı listede gösterilir: sevkiyatçı durağı koordinatla değil "Kadıköy Ana Depo"
        // ile tanır. Koordinat ise haritayı ve sürücü navigasyonunu besler. Sol birleşim —
        // adressiz durak da listelenmeli.
        var stops = await db.ManifestStops.AsNoTracking()
            .Where(s => s.ManifestId == request.Id)
            .OrderBy(s => s.Sequence)
            .Select(s => new ManifestStopDto(
                s.Id, s.Sequence, s.OrderId, s.PlaceId, s.Status, s.EstimatedArrival, s.ActualArrival,
                s.DistanceFromPrevMeters, s.StopType,
                db.Places.Where(p => p.Id == s.PlaceId).Select(p => p.Name).FirstOrDefault(),
                db.Places.Where(p => p.Id == s.PlaceId).Select(p => (double?)p.Location!.X).FirstOrDefault(),
                db.Places.Where(p => p.Id == s.PlaceId).Select(p => (double?)p.Location!.Y).FirstOrDefault()))
            .ToListAsync(cancellationToken);

        var loading = await LoadPlans.ManifestLoading.ReadAsync(db, [request.Id], cancellationToken);
        return new ManifestDetailDto(manifest with { Loading = loading.GetValueOrDefault(request.Id) }, stops);
    }
}
