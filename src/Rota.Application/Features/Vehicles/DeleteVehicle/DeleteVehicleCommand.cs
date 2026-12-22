using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Vehicles.DeleteVehicle;

/// <summary>Silme sonucu: bulunamadı, engellendi ya da silindi.</summary>
public sealed record DeleteVehicleResult(bool Found, bool Deleted, string? Error = null)
{
    public static readonly DeleteVehicleResult NotFound = new(false, false);
    public static DeleteVehicleResult Blocked(string error) => new(true, false, error);
    public static readonly DeleteVehicleResult Ok = new(true, true);
}

public sealed record DeleteVehicleCommand(Guid Id) : IRequest<DeleteVehicleResult>;

/// <summary>
/// Aracı siler — yalnızca geçmişi yoksa.
///
/// <para>Sürücüdeki gerekçenin aynısı: araca on dörde yakın tablo <c>VehicleId</c> ile
/// bakıyor ve hiçbiri yabancı anahtar değil. Silinen aracın sefer planları, bakım geçmişi
/// ve yakıt kayıtları elde kalır; üstelik bunlar mali raporlara giren kayıtlar. Geçmişi
/// olan araç bu yüzden silinmiyor, <c>Retired</c> ile filodan çıkarılıyor.</para>
///
/// <para>Filo üyeliği ve sürücü ataması geçmiş değil güncel bağ: silmeyi engellemek yerine
/// çözülüyorlar. Sürücünün <c>VehicleId</c>'si null'a çekiliyor — aksi hâlde sürücü olmayan
/// bir araca bağlı kalırdı.</para>
/// </summary>
internal sealed class DeleteVehicleHandler(IApplicationDbContext db) : IRequestHandler<DeleteVehicleCommand, DeleteVehicleResult>
{
    public async ValueTask<DeleteVehicleResult> Handle(DeleteVehicleCommand request, CancellationToken cancellationToken)
    {
        var vehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.Id == request.Id, cancellationToken);
        if (vehicle is null)
            return DeleteVehicleResult.NotFound;

        var id = request.Id;

        var referanslar = new (string Ad, int Adet)[]
        {
            ("sefer planı", await db.Manifests.CountAsync(m => m.VehicleId == id, cancellationToken)),
            ("yük planı", await db.LoadPlans.CountAsync(p => p.VehicleId == id, cancellationToken)),
            ("bakım kaydı", await db.Maintenances.CountAsync(m => m.VehicleId == id, cancellationToken)),
            ("bakım planı", await db.MaintenancePlans.CountAsync(p => p.VehicleId == id, cancellationToken)),
            ("arıza kaydı", await db.Issues.CountAsync(i => i.VehicleId == id, cancellationToken)),
            ("yakıt raporu", await db.FuelReports.CountAsync(f => f.VehicleId == id, cancellationToken)),
            ("sefer masrafı", await db.TripExpenses.CountAsync(t => t.VehicleId == id, cancellationToken)),
            ("masraf talebi", await db.ExpenseClaims.CountAsync(e => e.VehicleId == id, cancellationToken)),
            ("çalışma saati kaydı", await db.DutyRecords.CountAsync(d => d.VehicleId == id, cancellationToken)),
            ("sabit kıymet kaydı", await db.FixedAssets.CountAsync(a => a.VehicleId == id, cancellationToken)),
        };

        var engelleyen = referanslar.Where(r => r.Adet > 0).ToList();
        if (engelleyen.Count > 0)
        {
            var detay = string.Join(", ", engelleyen.Select(r => $"{r.Adet} {r.Ad}"));
            return DeleteVehicleResult.Blocked(
                $"Bu aracın geçmişi var ({detay}), silinemez. Filodan çıkarmak için kullanımdan kaldırın.");
        }

        var uyelikler = await db.FleetVehicles.Where(f => f.VehicleId == id).ToListAsync(cancellationToken);
        if (uyelikler.Count > 0)
            db.FleetVehicles.RemoveRange(uyelikler);

        var baglıSurucular = await db.Drivers.Where(d => d.VehicleId == id).ToListAsync(cancellationToken);
        foreach (var driver in baglıSurucular)
            driver.Update(driver.Name, driver.Phone, driver.Email, driver.DriversLicenseNumber, null, driver.VendorId);

        db.Vehicles.Remove(vehicle);
        await db.SaveChangesAsync(cancellationToken);
        return DeleteVehicleResult.Ok;
    }
}
