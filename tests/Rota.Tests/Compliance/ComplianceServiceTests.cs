using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Infrastructure.Compliance;

namespace Rota.Tests.Compliance;

/// <summary>
/// Belge servisinin yenileme, arşivleme ve filo taraması davranışı.
/// </summary>
[TestFixture]
public sealed class ComplianceServiceTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => ComplianceServiceTests.Now;
    }

    private TestApplicationDbContext _db = null!;
    private ComplianceService _service = null!;
    private Vehicle _vehicle = null!;
    private Driver _driver = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _service = new ComplianceService(_db, new FixedClock());

        _vehicle = Vehicle.Create("Çekici 1", plateNumber: "34 ABC 123");
        _driver = Driver.Create("Ahmet Yılmaz");

        _db.Vehicles.Add(_vehicle);
        _db.Drivers.Add(_driver);
        await _db.SaveChangesAsync();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private Task<ComplianceDocument> AddVehicleDocAsync(
        ComplianceDocumentType type, int expiresInDays) =>
        _service.UpsertAsync(DocumentHolderType.Vehicle, _vehicle.Id, type,
            Today.AddDays(-300), Today.AddDays(expiresInDays), $"BLG-{(int)type}");

    private async Task MakeVehicleCompliantAsync()
    {
        foreach (var type in ComplianceDocument.TypesFor(DocumentHolderType.Vehicle)
                     .Where(ComplianceDocument.IsBlocking))
            await AddVehicleDocAsync(type, 300);
    }

    private async Task MakeDriverCompliantAsync()
    {
        foreach (var type in ComplianceDocument.TypesFor(DocumentHolderType.Driver)
                     .Where(ComplianceDocument.IsBlocking))
            await _service.UpsertAsync(DocumentHolderType.Driver, _driver.Id, type,
                Today.AddDays(-300), Today.AddDays(300));
    }

    [Test]
    public async Task Yenileme_eskisini_arsive_duşurur()
    {
        await AddVehicleDocAsync(ComplianceDocumentType.Inspection, 10);
        await AddVehicleDocAsync(ComplianceDocumentType.Inspection, 380);

        var active = await _service.ListAsync(DocumentHolderType.Vehicle, _vehicle.Id);
        var all = await _service.ListAsync(DocumentHolderType.Vehicle, _vehicle.Id, includeArchived: true);

        Assert.Multiple(() =>
        {
            Assert.That(active, Has.Count.EqualTo(1), "değerlendirmeye yalnızca güncel belge girer");
            Assert.That(all, Has.Count.EqualTo(2), "geçmiş denetim için saklanır");
            Assert.That(active[0].ExpiresOn, Is.EqualTo(Today.AddDays(380)));
        });
    }

    [Test]
    public async Task Belgesiz_arac_yola_cikamaz()
    {
        var check = await _service.EvaluateAsync(DocumentHolderType.Vehicle, _vehicle.Id);

        Assert.That(check, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(check!.IsReady, Is.False);
            Assert.That(check.HolderName, Is.EqualTo("34 ABC 123"), "plaka gösterilmeli");
        });
    }

    [Test]
    public async Task Belgeleri_tam_arac_yola_cikabilir()
    {
        await MakeVehicleCompliantAsync();

        var check = await _service.EvaluateAsync(DocumentHolderType.Vehicle, _vehicle.Id);

        Assert.That(check!.IsReady, Is.True);
    }

    [Test]
    public async Task Olmayan_arac_null_doner()
    {
        Assert.That(await _service.EvaluateAsync(DocumentHolderType.Vehicle, Guid.NewGuid()), Is.Null);
    }

    [Test]
    public async Task Sefer_kontrolu_araci_ve_surucuyu_birlikte_degerlendirir()
    {
        await MakeVehicleCompliantAsync();

        var check = await _service.CheckDispatchAsync(_vehicle.Id, _driver.Id);

        Assert.Multiple(() =>
        {
            Assert.That(check.IsReady, Is.False, "sürücü belgeleri eksik");
            Assert.That(check.Vehicle!.IsReady, Is.True);
            Assert.That(check.Driver!.IsReady, Is.False);
            Assert.That(check.Reasons, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Ikisi_de_uygunsa_sefer_baslayabilir()
    {
        await MakeVehicleCompliantAsync();
        await MakeDriverCompliantAsync();

        var check = await _service.CheckDispatchAsync(_vehicle.Id, _driver.Id);

        Assert.That(check.IsReady, Is.True);
        Assert.That(check.Reasons, Is.Empty);
    }

    [Test]
    public async Task Gecmis_tarihli_kontrol_o_gunun_durumunu_verir()
    {
        // Belge dün doldu; bugün engelliyor ama bir ay önce engellemiyordu.
        await MakeVehicleCompliantAsync();
        await AddVehicleDocAsync(ComplianceDocumentType.Inspection, -1);

        var today = await _service.CheckDispatchAsync(_vehicle.Id, null);
        var lastMonth = await _service.CheckDispatchAsync(_vehicle.Id, null, Today.AddDays(-30));

        Assert.Multiple(() =>
        {
            Assert.That(today.IsReady, Is.False);
            Assert.That(lastMonth.IsReady, Is.True);
        });
    }

    [Test]
    public async Task Suresi_yaklasanlar_dolmuslar_once_siralanir()
    {
        await AddVehicleDocAsync(ComplianceDocumentType.Inspection, 20);
        await AddVehicleDocAsync(ComplianceDocumentType.TrafficInsurance, -5);
        await AddVehicleDocAsync(ComplianceDocumentType.ExhaustEmission, 5);

        var expiring = await _service.ExpiringAsync(30);

        Assert.That(expiring, Has.Count.EqualTo(3));
        Assert.Multiple(() =>
        {
            Assert.That(expiring[0].Type, Is.EqualTo(ComplianceDocumentType.TrafficInsurance));
            Assert.That(expiring[0].IsExpired, Is.True);
            Assert.That(expiring[1].Type, Is.EqualTo(ComplianceDocumentType.ExhaustEmission));
            Assert.That(expiring[2].Type, Is.EqualTo(ComplianceDocumentType.Inspection));
        });
    }

    [Test]
    public async Task Pencere_disindaki_belge_uyari_listesine_girmez()
    {
        await AddVehicleDocAsync(ComplianceDocumentType.Inspection, 120);

        Assert.That(await _service.ExpiringAsync(30), Is.Empty);
    }

    [Test]
    public async Task Suresiz_belge_uyari_listesine_girmez()
    {
        await _service.UpsertAsync(DocumentHolderType.Vehicle, _vehicle.Id,
            ComplianceDocumentType.Registration, Today.AddYears(-5));

        Assert.That(await _service.ExpiringAsync(3650), Is.Empty);
    }

    [Test]
    public async Task Arsivlenen_belge_uyari_vermez()
    {
        var document = await AddVehicleDocAsync(ComplianceDocumentType.Inspection, -5);

        Assert.That(await _service.ExpiringAsync(30), Has.Count.EqualTo(1));

        await _service.ArchiveAsync(document.Id);

        Assert.That(await _service.ExpiringAsync(30), Is.Empty);
    }

    [Test]
    public async Task Uyari_listesi_plaka_ve_sürücü_adini_cozer()
    {
        await AddVehicleDocAsync(ComplianceDocumentType.Inspection, 5);
        await _service.UpsertAsync(DocumentHolderType.Driver, _driver.Id,
            ComplianceDocumentType.Src, Today.AddDays(-300), Today.AddDays(7));

        var expiring = await _service.ExpiringAsync(30);
        var names = expiring.Select(e => e.HolderName).ToList();

        Assert.That(names, Does.Contain("34 ABC 123").And.Contains("Ahmet Yılmaz"));
    }
}
