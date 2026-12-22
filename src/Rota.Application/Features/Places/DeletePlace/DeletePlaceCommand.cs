using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Places.DeletePlace;

/// <summary>Silme sonucu: bulunamadı, engellendi ya da silindi.</summary>
public sealed record DeletePlaceResult(bool Found, bool Deleted, string? Error = null)
{
    public static readonly DeletePlaceResult NotFound = new(false, false);
    public static DeletePlaceResult Blocked(string error) => new(true, false, error);
    public static readonly DeletePlaceResult Ok = new(true, true);
}

public sealed record DeletePlaceCommand(Guid Id) : IRequest<DeletePlaceResult>;

/// <summary>
/// Adresi siler — yalnızca hiçbir yerde kullanılmıyorsa.
///
/// <para>Diğer varlıklardan farkı, adresin <b>ileriye dönük</b> de tehlikeli olması. Silinen
/// bir kişi ya da araç geçmiş belgede adını kaybediyordu; silinen bir adres ise henüz
/// teslim edilmemiş bir siparişin alma ya da bırakma noktasını görünmez yapar. Sürücü nereye
/// gideceğini bilemez.</para>
///
/// <para>Bu yüzden sipariş yükü, sefer durağı, depo, mağaza ve kişi/tedarikçi adresi
/// olarak kullanılan adres silinmiyor. Kullanılmayan adres serbestçe silinebiliyor —
/// yanlış girilmiş bir adresi temizlemek sık bir ihtiyaç.</para>
/// </summary>
internal sealed class DeletePlaceHandler(IApplicationDbContext db)
    : IRequestHandler<DeletePlaceCommand, DeletePlaceResult>
{
    public async ValueTask<DeletePlaceResult> Handle(DeletePlaceCommand request, CancellationToken cancellationToken)
    {
        var place = await db.Places.FirstOrDefaultAsync(p => p.Id == request.Id, cancellationToken);
        if (place is null)
            return DeletePlaceResult.NotFound;

        var id = request.Id;

        var referanslar = new (string Ad, int Adet)[]
        {
            ("sipariş yükü", await db.Payloads.CountAsync(
                p => p.PickupId == id || p.DropoffId == id || p.ReturnId == id, cancellationToken)),
            ("sipariş durağı", await db.Waypoints.CountAsync(w => w.PlaceId == id, cancellationToken)),
            ("sefer durağı", await db.ManifestStops.CountAsync(s => s.PlaceId == id, cancellationToken)),
            ("depo", await db.Warehouses.CountAsync(w => w.PlaceId == id, cancellationToken)),
            // Adres mağazanın kendisine değil şubesine bağlı (StoreLocation).
            ("mağaza şubesi", await db.StoreLocations.CountAsync(s => s.PlaceId == id, cancellationToken)),
            ("kişi kaydı", await db.Contacts.CountAsync(c => c.PlaceId == id, cancellationToken)),
            ("tedarikçi kaydı", await db.Vendors.CountAsync(v => v.PlaceId == id, cancellationToken)),
        };

        var engelleyen = referanslar.Where(r => r.Adet > 0).ToList();
        if (engelleyen.Count > 0)
        {
            var detay = string.Join(", ", engelleyen.Select(r => $"{r.Adet} {r.Ad}"));
            return DeletePlaceResult.Blocked(
                $"Bu adres kullanılıyor ({detay}), silinemez. "
                + "Önce ilgili kayıtlarda başka bir adres seçin.");
        }

        db.Places.Remove(place);
        await db.SaveChangesAsync(cancellationToken);
        return DeletePlaceResult.Ok;
    }
}
