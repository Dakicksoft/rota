using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.FuelReports;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Yakıt kaydı düzeltmesi.
///
/// <para>Fişten yanlış girilen litre ve tutar düzeltilebilmeli, ama <b>konum ve sefer bağı
/// korunmalı</b>: konumu sürücü uygulaması pompada yazıyor, sefer bağını kârlılık akışı
/// kuruyor. Düzeltme bunları da temizleseydi, kaydı düzelten muhasebeci farkında olmadan
/// yakıt giderini sefer kârlılığından düşürürdü.</para>
/// </summary>
[TestFixture]
public sealed class FuelReportUpdateTests : DatabaseTestBase
{
    [Test]
    public async Task Duzeltme_konumu_ve_sefer_bagini_korur()
    {
        Guid reportId;
        var manifestId = Guid.CreateVersion7();

        await using (var seed = NewContext())
        {
            var report = FuelReport.Create(
                vehicleId: null, driverId: null, volume: 45.5, volumeUnit: "L", amount: 92_000,
                odometer: 128_400, longitude: 29.0245, latitude: 40.9900);

            report.AttachToManifest(manifestId);
            seed.FuelReports.Add(report);
            await seed.SaveChangesAsync();
            reportId = report.Id;
        }

        await using (var db = NewContext())
        {
            // Pompa fişi 45,5 değil 54,5 litreymiş; tutar da düzeltiliyor.
            var ok = await new UpdateFuelReportHandler(db).Handle(
                new UpdateFuelReportCommand(reportId, null, null, 54.5, "L", 110_000, 128_400, "fiş düzeltildi"),
                default);

            Assert.That(ok, Is.True);
        }

        await using var check = NewContext();
        var after = await check.FuelReports.SingleAsync(f => f.Id == reportId);

        Assert.Multiple(() =>
        {
            Assert.That(after.Volume, Is.EqualTo(54.5));
            Assert.That(after.Amount, Is.EqualTo(110_000));
            Assert.That(after.Notes, Is.EqualTo("fiş düzeltildi"));

            // Asıl mesele bu ikisi.
            Assert.That(after.ManifestId, Is.EqualTo(manifestId), "sefer bağı korunmalı");
            Assert.That(after.Location, Is.Not.Null, "pompadaki konum korunmalı");
        });
    }

    [Test]
    public async Task Olmayan_kayit_false_doner()
    {
        await using var db = NewContext();

        var ok = await new UpdateFuelReportHandler(db).Handle(
            new UpdateFuelReportCommand(Guid.NewGuid(), null, null, 10, "L", 1000, null, null), default);

        Assert.That(ok, Is.False);
    }
}
