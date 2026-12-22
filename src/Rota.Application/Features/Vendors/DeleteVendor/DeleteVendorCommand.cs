using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Vendors.DeleteVendor;

/// <summary>Silme sonucu: bulunamadı, engellendi ya da silindi.</summary>
public sealed record DeleteVendorResult(bool Found, bool Deleted, string? Error = null)
{
    public static readonly DeleteVendorResult NotFound = new(false, false);
    public static DeleteVendorResult Blocked(string error) => new(true, false, error);
    public static readonly DeleteVendorResult Ok = new(true, true);
}

public sealed record DeleteVendorCommand(Guid Id) : IRequest<DeleteVendorResult>;

/// <summary>
/// Tedarikçiyi siler — yalnızca ticari geçmişi yoksa.
///
/// <para>Silme yumuşak; satır duruyor ama süzgeç gizlediği için satın alma siparişleri,
/// taşıyıcı hakedişleri ve çek/senet kayıtları tedarikçi adını kaybeder. Hakedişte
/// taşıyıcının kim olduğunun görünmemesi, ödemenin kime yapıldığını belirsizleştirir.</para>
///
/// <para>Bağlar ile geçmiş burada ayrılıyor: sürücü, araç, filo ve stok kartındaki
/// tedarikçi alanları güncel atamalar — engellemek yerine çözülüyorlar. Aksi hâlde
/// silinmiş bir tedarikçiye bağlı araç, ekranda var olmayan bir firmayı gösterirdi.</para>
/// </summary>
internal sealed class DeleteVendorHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteVendorCommand, DeleteVendorResult>
{
    public async ValueTask<DeleteVendorResult> Handle(DeleteVendorCommand request, CancellationToken cancellationToken)
    {
        var vendor = await db.Vendors.FirstOrDefaultAsync(v => v.Id == request.Id, cancellationToken);
        if (vendor is null)
            return DeleteVendorResult.NotFound;

        var id = request.Id;

        var referanslar = new (string Ad, int Adet)[]
        {
            ("satın alma siparişi", await db.PurchaseOrders.CountAsync(p => p.VendorId == id, cancellationToken)),
            ("taşıyıcı hakedişi", await db.CarrierSettlements.CountAsync(s => s.VendorId == id, cancellationToken)),
            // Evrak tedarikçiye ya karşı taraf olarak (PartyId, çok biçimli) ya da ciro
            // edilerek (EndorsedToVendorId) bağlanıyor; ikisi de ödeme zincirinin parçası.
            ("çek/senet kaydı", await db.NegotiableInstruments.CountAsync(
                n => n.PartyId == id || n.EndorsedToVendorId == id, cancellationToken)),
            // Tedarikçi siparişte müşteri ya da aracı olarak da geçebiliyor (çok biçimli alan).
            ("sipariş", await db.Orders.CountAsync(
                o => o.CustomerId == id || o.FacilitatorId == id, cancellationToken)),
        };

        var engelleyen = referanslar.Where(r => r.Adet > 0).ToList();
        if (engelleyen.Count > 0)
        {
            var detay = string.Join(", ", engelleyen.Select(r => $"{r.Adet} {r.Ad}"));
            return DeleteVendorResult.Blocked(
                $"Bu tedarikçinin ticari geçmişi var ({detay}), silinemez. "
                + "Artık çalışmıyorsanız pasife alın — geçmiş belgelerde adı görünmeye devam eder.");
        }

        // Güncel bağlar: engellemek yerine çözülüyor.
        foreach (var driver in await db.Drivers.Where(d => d.VendorId == id).ToListAsync(cancellationToken))
            driver.Update(driver.Name, driver.Phone, driver.Email, driver.DriversLicenseNumber, driver.VehicleId, null);

        foreach (var vehicle in await db.Vehicles.Where(v => v.VendorId == id).ToListAsync(cancellationToken))
            vehicle.Update(vehicle.Name, vehicle.PlateNumber, vehicle.Make, vehicle.Model, vehicle.Year, vehicle.Vin, null);

        foreach (var fleet in await db.Fleets.Where(f => f.VendorId == id).ToListAsync(cancellationToken))
            fleet.Update(fleet.Name, fleet.Task, fleet.Color, fleet.ServiceAreaId, fleet.ZoneId, null, fleet.ParentFleetId);

        foreach (var item in await db.StockItems.Where(i => i.PreferredVendorId == id).ToListAsync(cancellationToken))
            item.Update(item.Name, item.Unit, item.ReorderLevel, null);

        db.Vendors.Remove(vendor);
        await db.SaveChangesAsync(cancellationToken);
        return DeleteVendorResult.Ok;
    }
}
