using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Common;

namespace Rota.Application.Features.Drivers.FindClosestDrivers;

/// <summary>Noktaya yakın bir sürücü.</summary>
/// <param name="Online">
/// Sürücünün uygulaması şu an açık mı. <b>Süzgeç değil, bilgi:</b> sonuç kümesini daraltmıyor,
/// yalnızca çağırana bunu bildiriyor.
/// </param>
/// <param name="LastSeenAt">Son isteğin zamanı; hiç bağlanmamışsa <c>null</c>.</param>
public sealed record ClosestDriverDto(
    Guid Id, string PublicId, string Name, double Longitude, double Latitude, double DistanceMeters,
    bool Online = false, DateTime? LastSeenAt = null);

/// <summary>
/// Verilen konuma en yakın <b>müsait</b> sürücüler (Fleetbase <c>findClosestDrivers</c> karşılığı).
/// PostGIS spatial arama. Adhoc atama ve sürücü ping'i için temel.
///
/// <para><b>Çevrimiçilik süzgeç değil.</b> Bir dönem "available + online" aranıyordu ve bu iki
/// sorun üretiyordu: saklanan <c>Online</c> bayrağı yalnızca seed tarafından yazıldığı için gerçek
/// filoda sonuç hep boş dönüyordu; bayrak düzeltildikten sonra da telefonu o an kapalı olan bir
/// sürücü — vardiyada olsa bile — dispeçin gözünden kayboluyordu. Atanabilirliğin ölçütü
/// müsaitlik; telefonun açık olup olmaması <see cref="ClosestDriverDto.Online"/> ile bildiriliyor
/// ve kararı çağıran veriyor.</para>
/// </summary>
public sealed record FindClosestDriversQuery(double Longitude, double Latitude, double RadiusMeters = 6000, int Limit = 10)
    : IRequest<IReadOnlyList<ClosestDriverDto>>;

internal sealed class FindClosestDriversHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<FindClosestDriversQuery, IReadOnlyList<ClosestDriverDto>>
{
    // Not: SRID 4326 geometri mesafesi derece cinsindendir; metreye yaklaşık çeviririz. Enleme göre
    // boylam derecesi kısalır → bu bir "yakınlık" sezgiselidir. Kesin metre için geography'e cast
    // eden bir sürüm sonra eklenebilir (2f/optimizasyon).
    private const double MetersPerDegree = 111_320d;

    public async ValueTask<IReadOnlyList<ClosestDriverDto>> Handle(FindClosestDriversQuery request, CancellationToken cancellationToken)
    {
        var point = GeoFactory.Point(request.Longitude, request.Latitude);
        var radiusDegrees = Math.Max(0.0001, request.RadiusMeters / MetersPerDegree);
        var limit = Math.Clamp(request.Limit, 1, 100);

        // Süzmüyor, yalnızca işaretliyor: sonuçta çevrimdışı sürücü de var ve bunu çağıran görüyor.
        var onlineSince = dateTime.Now - Driver.OnlineWindow;

        var rows = await db.Drivers.AsNoTracking()
            .Where(d => d.Location != null && d.Status == "available"
                        && d.Location.IsWithinDistance(point, radiusDegrees))
            .OrderBy(d => d.Location!.Distance(point))
            .Take(limit)
            .Select(d => new
            {
                d.Id,
                d.PublicId,
                d.Name,
                Lng = d.Location!.X,
                Lat = d.Location.Y,
                DistanceDeg = d.Location.Distance(point),
                Online = d.LastSeenAt != null && d.LastSeenAt >= onlineSince,
                d.LastSeenAt,
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new ClosestDriverDto(
                r.Id, r.PublicId, r.Name, r.Lng, r.Lat, Math.Round(r.DistanceDeg * MetersPerDegree),
                r.Online, r.LastSeenAt))
            .ToList();
    }
}
