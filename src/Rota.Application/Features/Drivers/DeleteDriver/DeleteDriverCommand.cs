using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Drivers.DeleteDriver;

/// <summary>Silme sonucu: bulunamadı, engellendi ya da silindi.</summary>
public sealed record DeleteDriverResult(bool Found, bool Deleted, string? Error = null)
{
    public static readonly DeleteDriverResult NotFound = new(false, false);
    public static DeleteDriverResult Blocked(string error) => new(true, false, error);
    public static readonly DeleteDriverResult Ok = new(true, true);
}

public sealed record DeleteDriverCommand(Guid Id) : IRequest<DeleteDriverResult>;

/// <summary>
/// Sürücüyü siler — ama yalnızca geçmişi yoksa.
///
/// <para>Sürücüye sefer planından bordroya kadar bir düzine tablo <c>DriverId</c> ile
/// bakıyor ve bunlar yabancı anahtar değil, gevşek Guid alanları. Yani veritabanı sert
/// silmeyi engellemez: kayıt gider, ona işaret eden sefer ve masraf satırları elde kalır
/// ve ekranlarda "—" olarak görünür. Geçmişi olan sürücü bu yüzden silinmiyor; onun yerine
/// pasife alınması isteniyor (<see cref="SetDriverStatus.SetDriverStatusCommand"/>), çünkü
/// gerçekte istenen şey zaten "artık görev vermeyin", "hiç var olmamış say" değil.</para>
///
/// <para>Filo üyeliği bu kuralın dışında: geçmiş değil, güncel bir bağ. Silmeyi engellemek
/// yerine üyelik satırları da kaldırılıyor.</para>
/// </summary>
internal sealed class DeleteDriverHandler(IApplicationDbContext db) : IRequestHandler<DeleteDriverCommand, DeleteDriverResult>
{
    public async ValueTask<DeleteDriverResult> Handle(DeleteDriverCommand request, CancellationToken cancellationToken)
    {
        var driver = await db.Drivers.FirstOrDefaultAsync(d => d.Id == request.Id, cancellationToken);
        if (driver is null)
            return DeleteDriverResult.NotFound;

        var id = request.Id;

        // Kullanıcıya hangi kaydın engellediğini söyleyebilmek için tek tek sayılıyor;
        // tek bir "referans var" mesajı, sebebi bulmak için ekran ekran aramak demekti.
        var referanslar = new (string Ad, int Adet)[]
        {
            ("sefer planı", await db.Manifests.CountAsync(m => m.DriverId == id, cancellationToken)),
            ("arıza kaydı", await db.Issues.CountAsync(i => i.DriverId == id, cancellationToken)),
            ("yakıt raporu", await db.FuelReports.CountAsync(f => f.DriverId == id, cancellationToken)),
            ("çalışma saati kaydı", await db.DutyRecords.CountAsync(d => d.DriverId == id, cancellationToken)),
            ("personel kaydı", await db.Employees.CountAsync(e => e.DriverId == id, cancellationToken)),
            ("sefer masrafı", await db.TripExpenses.CountAsync(t => t.DriverId == id, cancellationToken)),
            ("masraf talebi", await db.ExpenseClaims.CountAsync(e => e.DriverId == id, cancellationToken)),
            ("avans kaydı", await db.CashAdvances.CountAsync(c => c.DriverId == id, cancellationToken)),
            ("koli okutması", await db.ParcelScans.CountAsync(p => p.DriverId == id, cancellationToken)),
        };

        var engelleyen = referanslar.Where(r => r.Adet > 0).ToList();
        if (engelleyen.Count > 0)
        {
            var detay = string.Join(", ", engelleyen.Select(r => $"{r.Adet} {r.Ad}"));
            return DeleteDriverResult.Blocked(
                $"Bu sürücünün geçmişi var ({detay}), silinemez. Görev verilmesini durdurmak için pasife alın.");
        }

        // Üyelik bir bağ, geçmiş değil — silmeyi engellemek yerine temizleniyor.
        var uyelikler = await db.FleetDrivers.Where(f => f.DriverId == id).ToListAsync(cancellationToken);
        if (uyelikler.Count > 0)
            db.FleetDrivers.RemoveRange(uyelikler);

        db.Drivers.Remove(driver);
        await db.SaveChangesAsync(cancellationToken);
        return DeleteDriverResult.Ok;
    }
}
