using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Drivers.GetDriverTrack;

public sealed record TrackPointDto(
    double Longitude, double Latitude, DateTime RecordedAt, double? Speed, double? Heading);

/// <summary>
/// Bir sürücünün son birkaç saatlik konum izi — canlı haritada marker'a tıklayınca çizilen rota.
///
/// <para>Veri yeni değil: <c>UpdateDriverLocationCommand</c> her bildirimde bir <c>Position</c>
/// kırıntısı yazıyordu, ama okuyan hiçbir uç yoktu. Marker yalnızca son noktayı gösterdiği için
/// "bu sürücü son bir saatte nerelerden geçti" sorusunun konsolda cevabı bulunmuyordu.</para>
///
/// <para><b>Kiracı süzgeci global filtreden geliyor</b> (<c>Position</c> → <c>ICompanyScoped</c>):
/// sürücü kimliği tahmin edilse bile başka şirketin izi dönmüyor.</para>
/// </summary>
/// <param name="Hours">Geriye bakılacak süre. 24 saatle sınırlanıyor — daha uzunu haritada okunaksız
/// bir yumak, sorguda ise indeksin dar tuttuğu aralığın dışına çıkmak demek.</param>
/// <param name="Limit">Nokta tavanı. 30 saniyelik bildirim aralığında 500 nokta ≈ 4 saat.</param>
public sealed record GetDriverTrackQuery(Guid DriverId, int Hours = 4, int Limit = 500)
    : IRequest<IReadOnlyList<TrackPointDto>>;

internal sealed class GetDriverTrackHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetDriverTrackQuery, IReadOnlyList<TrackPointDto>>
{
    public async ValueTask<IReadOnlyList<TrackPointDto>> Handle(
        GetDriverTrackQuery request, CancellationToken cancellationToken)
    {
        var hours = Math.Clamp(request.Hours, 1, 24);
        var limit = Math.Clamp(request.Limit, 1, 2000);
        var since = dateTime.Now.AddHours(-hours);

        // En yeniden geriye alınıp sonra ters çevriliyor. Tavan aşıldığında kesilmesi gereken
        // uç izin başı: dispeç sürücünün az önce nereden geldiğine bakıyor, vardiyanın ilk
        // saatine değil. Baştan alsaydık tavana takılan iz, şu anki konuma hiç ulaşmazdı.
        var rows = await db.Positions.AsNoTracking()
            .Where(p => p.SubjectType == "driver"
                        && p.SubjectId == request.DriverId
                        && p.RecordedAt >= since)
            .OrderByDescending(p => p.RecordedAt)
            .Take(limit)
            .Select(p => new TrackPointDto(
                p.Coordinates.X, p.Coordinates.Y, p.RecordedAt, p.Speed, p.Heading))
            .ToListAsync(cancellationToken);

        rows.Reverse();
        return rows;
    }
}
