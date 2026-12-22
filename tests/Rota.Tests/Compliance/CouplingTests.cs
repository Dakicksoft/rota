using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Infrastructure.Compliance;

namespace Rota.Tests.Compliance;

/// <summary>
/// Çekici–dorse eşleşmesi.
///
/// <para>Araç tek varlıktı; dorse ayrı plakaya, ayrı muayeneye ve ayrı sigortaya tabi
/// olmasına rağmen sistemde yoktu. Türkiye'de FTL operasyonunun standardı çekici–dorse
/// ayrımıdır: bir çekici gün içinde iki üç dorse çeker, dorse müşteride bırakılır.</para>
/// </summary>
[TestFixture]
public sealed class CouplingTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => CouplingTests.Now;
    }

    private sealed class StubUser : ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Guid? UserId { get; } = Guid.Parse("11111111-1111-1111-1111-111111111111");
        public Guid? CompanyId { get; } = Guid.Parse("22222222-2222-2222-2222-222222222222");
    }

    private TestApplicationDbContext _db = null!;
    private CouplingService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _service = new CouplingService(_db, new StubUser(), new FixedClock());
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<Vehicle> VehicleAsync(string plate, VehicleUnitType unitType)
    {
        var vehicle = Vehicle.Create(plate, plateNumber: plate);
        vehicle.SetUnitType(unitType);

        _db.Vehicles.Add(vehicle);
        await _db.SaveChangesAsync();
        return vehicle;
    }

    private Task<Vehicle> TractorAsync(string plate = "34ABC123") =>
        VehicleAsync(plate, VehicleUnitType.Tractor);

    private Task<Vehicle> TrailerAsync(string plate = "34TR456") =>
        VehicleAsync(plate, VehicleUnitType.Trailer);

    // ── Bağlama ──────────────────────────────────────────────────────────────

    [Test]
    public async Task Cekiciye_dorse_baglanir()
    {
        var tractor = await TractorAsync();
        var trailer = await TrailerAsync();

        var result = await _service.AttachAsync(tractor.Id, trailer.Id);

        Assert.That(result.Success, Is.True);
        Assert.That((await _service.CurrentTrailerAsync(tractor.Id))?.Id, Is.EqualTo(trailer.Id));
    }

    [Test]
    public async Task Cekici_ayni_anda_iki_dorse_cekemez()
    {
        // Fizik kuralı; ihlali dorse envanterini anlamsızlaştırır.
        var tractor = await TractorAsync();
        var first = await TrailerAsync("34TR001");
        var second = await TrailerAsync("34TR002");

        await _service.AttachAsync(tractor.Id, first.Id);
        var result = await _service.AttachAsync(tractor.Id, second.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("zaten"));
        });
    }

    [Test]
    public async Task Dorse_ayni_anda_iki_cekiciye_baglanamaz()
    {
        var first = await TractorAsync("34ABC001");
        var second = await TractorAsync("34ABC002");
        var trailer = await TrailerAsync();

        await _service.AttachAsync(first.Id, trailer.Id);
        var result = await _service.AttachAsync(second.Id, trailer.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("başka bir çekiciye"));
        });
    }

    [Test]
    public async Task Tek_parca_kamyona_dorse_baglanmaz()
    {
        var rigid = await VehicleAsync("34KMY001", VehicleUnitType.Rigid);
        var trailer = await TrailerAsync();

        var result = await _service.AttachAsync(rigid.Id, trailer.Id);

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Does.Contain("çekici değil"));
    }

    [Test]
    public async Task Cekici_dorse_yerine_baglanamaz()
    {
        var first = await TractorAsync("34ABC001");
        var second = await TractorAsync("34ABC002");

        var result = await _service.AttachAsync(first.Id, second.Id);

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Does.Contain("dorse değil"));
    }

    [Test]
    public async Task Arac_kendisine_baglanamaz()
    {
        var tractor = await TractorAsync();

        Assert.That((await _service.AttachAsync(tractor.Id, tractor.Id)).Success, Is.False);
    }

    // ── Ayırma ───────────────────────────────────────────────────────────────

    [Test]
    public async Task Dorse_ayrilinca_cekici_bosalir()
    {
        var tractor = await TractorAsync();
        var trailer = await TrailerAsync();

        await _service.AttachAsync(tractor.Id, trailer.Id);
        var result = await _service.DetachAsync(tractor.Id);

        Assert.Multiple(async () =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(await _service.CurrentTrailerAsync(tractor.Id), Is.Null);
        });
    }

    [Test]
    public async Task Bagli_dorsesi_olmayan_cekici_ayrilamaz()
    {
        var tractor = await TractorAsync();

        Assert.That((await _service.DetachAsync(tractor.Id)).Success, Is.False);
    }

    [Test]
    public async Task Ayrildiktan_sonra_dorse_yeniden_baglanabilir()
    {
        // Drop & hook: dorse müşteride bırakılır, sonra başka çekici alır.
        var first = await TractorAsync("34ABC001");
        var second = await TractorAsync("34ABC002");
        var trailer = await TrailerAsync();

        await _service.AttachAsync(first.Id, trailer.Id);
        await _service.DetachAsync(first.Id);

        Assert.That((await _service.AttachAsync(second.Id, trailer.Id)).Success, Is.True);
    }

    // ── Geçmiş ve envanter ───────────────────────────────────────────────────

    [Test]
    public async Task Esleme_gecmisi_korunur()
    {
        // "O gün hangi dorse" sorusunun cevabı; tek bir güncel alan bunu silerdi.
        var tractor = await TractorAsync();
        var first = await TrailerAsync("34TR001");
        var second = await TrailerAsync("34TR002");

        await _service.AttachAsync(tractor.Id, first.Id);
        await _service.DetachAsync(tractor.Id);
        await _service.AttachAsync(tractor.Id, second.Id);

        var history = await _service.HistoryAsync(tractor.Id);

        Assert.Multiple(() =>
        {
            Assert.That(history, Has.Count.EqualTo(2));
            Assert.That(history.Count(c => c.IsActive), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Envanter_bagli_ve_bostaki_dorseleri_ayirir()
    {
        var tractor = await TractorAsync();
        var attached = await TrailerAsync("34TR001");
        await TrailerAsync("34TR002");

        await _service.AttachAsync(tractor.Id, attached.Id);

        var all = await _service.TrailersAsync();
        var free = await _service.TrailersAsync(availableOnly: true);

        Assert.Multiple(() =>
        {
            Assert.That(all, Has.Count.EqualTo(2));
            Assert.That(free, Has.Count.EqualTo(1));
            Assert.That(free[0].TrailerPlate, Is.EqualTo("34TR002"));
            Assert.That(all.Single(t => t.IsAttached).TractorPlate, Is.EqualTo("34ABC123"));
        });
    }

    [Test]
    public async Task Envanter_cekicileri_listelemez()
    {
        await TractorAsync();
        await TrailerAsync();

        Assert.That(await _service.TrailersAsync(), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Sefere_baglanan_dorse_sefere_yazilir()
    {
        // e-İrsaliyedeki dorse plakası ve kapasite kontrolü buradan okunur.
        var tractor = await TractorAsync();
        var trailer = await TrailerAsync();

        var manifest = Manifest.Create(null, tractor.Id);
        _db.Manifests.Add(manifest);
        await _db.SaveChangesAsync();

        await _service.AttachAsync(tractor.Id, trailer.Id, manifest.Id);

        Assert.That((await _db.Manifests.SingleAsync(m => m.Id == manifest.Id)).TrailerId,
            Is.EqualTo(trailer.Id));
    }

    // ── Belge kuralları ──────────────────────────────────────────────────────

    [Test]
    public void Dorseden_motora_bagli_belgeler_istenmez()
    {
        // Dorsenin motoru yok: egzoz ve takograf çekicinin belgeleri. Dorseden bunları
        // istemek, hiç alınamayacak bir belge yüzünden aracın sürekli eksik görünmesi.
        Assert.Multiple(() =>
        {
            Assert.That(ComplianceDocument.AppliesTo(
                ComplianceDocumentType.ExhaustEmission, VehicleUnitType.Trailer), Is.False);

            Assert.That(ComplianceDocument.AppliesTo(
                ComplianceDocumentType.TachographCalibration, VehicleUnitType.Trailer), Is.False);

            Assert.That(ComplianceDocument.AppliesTo(
                ComplianceDocumentType.ExhaustEmission, VehicleUnitType.Tractor), Is.True);
        });
    }

    [Test]
    public void Dorse_muayene_ve_sigortaya_tabi()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ComplianceDocument.AppliesTo(
                ComplianceDocumentType.Inspection, VehicleUnitType.Trailer), Is.True);

            Assert.That(ComplianceDocument.AppliesTo(
                ComplianceDocumentType.TrafficInsurance, VehicleUnitType.Trailer), Is.True);

            Assert.That(ComplianceDocument.AppliesTo(
                ComplianceDocumentType.Registration, VehicleUnitType.Trailer), Is.True);
        });
    }

    [Test]
    public void Dorse_belge_listesi_cekiciden_kisa()
    {
        Assert.That(
            ComplianceDocument.TypesFor(VehicleUnitType.Trailer).Count,
            Is.LessThan(ComplianceDocument.TypesFor(VehicleUnitType.Tractor).Count));
    }

    [Test]
    public void Surucu_belgesi_araca_verilmez()
    {
        Assert.That(ComplianceDocument.AppliesTo(
            ComplianceDocumentType.DrivingLicence, VehicleUnitType.Trailer), Is.False);
    }
}
