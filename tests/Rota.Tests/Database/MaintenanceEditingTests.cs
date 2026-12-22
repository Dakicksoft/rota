using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.Maintenances;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Bakım kaydı düzeltme ve silme.
///
/// <para>Asıl mesele <b>toplam maliyet</b>: işçilik ve parça düzeltilirken toplam da
/// yeniden hesaplanmalı. Dışarıdan alınsaydı ya da olduğu gibi bırakılsaydı filo gideri
/// raporu sessizce yanlış kalırdı — bakım maliyetleri araç kârlılığına giriyor.</para>
///
/// <para>Durum korunuyor: kapanmış bir bakımın maliyetini düzeltmek onu yeniden
/// açmamalı.</para>
/// </summary>
[TestFixture]
public sealed class MaintenanceEditingTests : DatabaseTestBase
{
    private async Task<Maintenance> SeedCompletedAsync()
    {
        await using var db = NewContext();

        var maintenance = Maintenance.Create(
            vehicleId: null, "Periyodik bakım 60.000 km", "preventive",
            laborCost: 150_000, partsCost: 250_000);

        maintenance.Complete(new DateTime(2026, 4, 10, 9, 0, 0, DateTimeKind.Utc));

        db.Maintenances.Add(maintenance);
        await db.SaveChangesAsync();
        return maintenance;
    }

    [Test]
    public async Task Duzeltme_toplam_maliyeti_yeniden_hesapliyor()
    {
        var maintenance = await SeedCompletedAsync();
        Assert.That(maintenance.TotalCost, Is.EqualTo(400_000), "başlangıç toplamı");

        await using (var db = NewContext())
        {
            // Parça faturası 2.500 değil 3.100 TL'ymiş.
            var ok = await new UpdateMaintenanceHandler(db).Handle(
                new UpdateMaintenanceCommand(
                    maintenance.Id, null, "Periyodik bakım 60.000 km", "preventive",
                    "Fatura düzeltildi.", 150_000, 310_000, null, 60_000),
                default);

            Assert.That(ok, Is.True);
        }

        await using var check = NewContext();
        var after = await check.Maintenances.SingleAsync(m => m.Id == maintenance.Id);

        Assert.Multiple(() =>
        {
            Assert.That(after.PartsCost, Is.EqualTo(310_000));

            // Toplam eski değerde kalsaydı filo gideri raporu 6.000 TL eksik gösterirdi.
            Assert.That(after.TotalCost, Is.EqualTo(460_000));

            // Kapanmış bakım kapalı kalmalı.
            Assert.That(after.Status, Is.EqualTo("completed"));
            Assert.That(after.CompletedAt, Is.Not.Null);
        });
    }

    [Test]
    public async Task Maliyet_sifira_inerse_toplam_bosaliyor()
    {
        var maintenance = await SeedCompletedAsync();

        await using (var db = NewContext())
        {
            // Garanti kapsamına girdi: ücret alınmadı.
            await new UpdateMaintenanceHandler(db).Handle(
                new UpdateMaintenanceCommand(
                    maintenance.Id, null, "Periyodik bakım 60.000 km", "preventive",
                    "Garanti kapsamında.", 0, 0, null, null),
                default);
        }

        await using var check = NewContext();
        var after = await check.Maintenances.SingleAsync(m => m.Id == maintenance.Id);

        // Sıfır yerine null: "maliyet girilmemiş" ile "ücretsiz" ayrımı raporlarda önemli.
        Assert.That(after.TotalCost, Is.Null);
    }

    [Test]
    public async Task Bakim_kaydi_silinebiliyor()
    {
        var maintenance = await SeedCompletedAsync();

        await using var db = NewContext();
        var ok = await new DeleteMaintenanceHandler(db).Handle(
            new DeleteMaintenanceCommand(maintenance.Id), default);

        Assert.That(ok, Is.True);

        await using var check = NewContext();
        Assert.That(await check.Maintenances.AnyAsync(m => m.Id == maintenance.Id), Is.False);
    }
}
