using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Infrastructure.People;

namespace Rota.Tests.People;

/// <summary>
/// İzin bakiyesi ve talep akışı. Bakiye saklanmaz, hesaplanır: geçmişe dönük
/// düzeltmeler kendiliğinden yansımalı.
/// </summary>
[TestFixture]
public sealed class HumanResourcesServiceTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);
    private static readonly DateOnly Hired = new(2020, 3, 15);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => HumanResourcesServiceTests.Now;
    }

    private sealed class StubUser : ICurrentUserAccessor
    {
        public ClaimsPrincipal? User => null;
        public Guid? UserId => Guid.CreateVersion7();
        public Guid? CompanyId => null;
    }

    private TestApplicationDbContext _db = null!;
    private HumanResourcesService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _service = new HumanResourcesService(_db, new StubUser(), new TestNumberSequences(_db), new FixedClock());
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private Task<Employee> HireAsync(DateOnly? hiredOn = null, int carriedOver = 0) =>
        _service.CreateEmployeeAsync("Ahmet Yılmaz", hiredOn ?? Hired, 75_000_00,
            carriedOverLeaveDays: carriedOver);

    [Test]
    public async Task Personel_numarasi_sirayla_uretilir()
    {
        var first = await HireAsync();
        var second = await HireAsync();

        Assert.Multiple(() =>
        {
            Assert.That(first.Number, Is.EqualTo("PRS-0001"));
            Assert.That(second.Number, Is.EqualTo("PRS-0002"));
        });
    }

    [Test]
    public async Task Bakiye_kidemden_hesaplanir()
    {
        var employee = await HireAsync();
        var balance = await _service.BalanceAsync(employee.Id);

        Assert.That(balance, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(balance!.ServiceYears, Is.EqualTo(6));
            Assert.That(balance.AnnualDays, Is.EqualTo(20), "altıncı yıl orta dilim");
            Assert.That(balance.Accrued, Is.EqualTo(5 * 14 + 20));
            Assert.That(balance.Available, Is.EqualTo(balance.Accrued));
        });
    }

    [Test]
    public async Task Olmayan_personelde_bakiye_null()
    {
        Assert.That(await _service.BalanceAsync(Guid.NewGuid()), Is.Null);
    }

    [Test]
    public async Task Onaylanan_izin_bakiyeden_duser()
    {
        var employee = await HireAsync();

        // 22–26 Haziran 2026: pazartesiden cumaya tam bir iş haftası.
        var (request, _) = await _service.RequestLeaveAsync(
            employee.Id, LeaveType.Annual, Today.AddDays(7), Today.AddDays(11));

        await _service.ApproveLeaveAsync(request!.Id);

        var balance = await _service.BalanceAsync(employee.Id);

        Assert.Multiple(() =>
        {
            Assert.That(balance!.Used, Is.EqualTo(5), "hafta içi beş gün");
            Assert.That(balance.Pending, Is.Zero);
        });
    }

    [Test]
    public async Task Bekleyen_talep_kullanilabilir_bakiyeyi_dusurur()
    {
        var employee = await HireAsync();
        await _service.RequestLeaveAsync(employee.Id, LeaveType.Annual,
            Today.AddDays(7), Today.AddDays(11));

        var balance = await _service.BalanceAsync(employee.Id);

        Assert.Multiple(() =>
        {
            Assert.That(balance!.Pending, Is.EqualTo(5));
            Assert.That(balance.Available, Is.EqualTo(balance.Accrued - 5));
            Assert.That(balance.Remaining, Is.EqualTo(balance.Accrued), "onaylanmadı, henüz düşmedi");
        });
    }

    [Test]
    public async Task Hafta_sonu_izin_gununden_sayilmaz()
    {
        // 20-21 Haziran 2026 cumartesi-pazar.
        var employee = await HireAsync();
        var (request, _) = await _service.RequestLeaveAsync(
            employee.Id, LeaveType.Annual, new DateOnly(2026, 6, 19), new DateOnly(2026, 6, 22));

        Assert.That(request!.Days, Is.EqualTo(2), "cuma ve pazartesi");
    }

    [Test]
    public async Task Bakiyeyi_asan_talep_reddedilir()
    {
        var employee = await HireAsync(Today.AddYears(-1).AddDays(-1));

        var (request, error) = await _service.RequestLeaveAsync(
            employee.Id, LeaveType.Annual, Today.AddDays(10), Today.AddDays(40), days: 20);

        Assert.Multiple(() =>
        {
            Assert.That(request, Is.Null);
            Assert.That(error, Does.Contain("Kullanılabilir izin 14"));
        });
    }

    [Test]
    public async Task Rapor_bakiyeye_bakmadan_girilebilir()
    {
        // Bir yılı dolmamış personelin yıllık izni yok ama raporu olabilir.
        var employee = await HireAsync(Today.AddMonths(-3));

        var (request, error) = await _service.RequestLeaveAsync(
            employee.Id, LeaveType.Sick, Today.AddDays(1), Today.AddDays(3));

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(request, Is.Not.Null);
        });
    }

    [Test]
    public async Task Cakisan_izin_reddedilir()
    {
        // Aynı güne iki izin bakiyeyi iki kez düşürürdü.
        var employee = await HireAsync();
        await _service.RequestLeaveAsync(employee.Id, LeaveType.Annual,
            Today.AddDays(10), Today.AddDays(14));

        var (request, error) = await _service.RequestLeaveAsync(
            employee.Id, LeaveType.Annual, Today.AddDays(13), Today.AddDays(17));

        Assert.Multiple(() =>
        {
            Assert.That(request, Is.Null);
            Assert.That(error, Does.Contain("zaten bir izin talebi"));
        });
    }

    [Test]
    public async Task Reddedilen_izinden_sonra_ayni_tarihe_talep_acilabilir()
    {
        var employee = await HireAsync();
        var (first, _) = await _service.RequestLeaveAsync(employee.Id, LeaveType.Annual,
            Today.AddDays(10), Today.AddDays(14));

        await _service.RejectLeaveAsync(first!.Id, "Yoğun dönem");

        var (second, error) = await _service.RequestLeaveAsync(
            employee.Id, LeaveType.Annual, Today.AddDays(10), Today.AddDays(14));

        Assert.That(error, Is.Null);
        Assert.That(second, Is.Not.Null);
    }

    [Test]
    public async Task Ayrilmis_personele_izin_girilemez()
    {
        var employee = await HireAsync();
        await _service.TerminateAsync(employee.Id, Today.AddDays(-1), "İstifa");

        var (request, error) = await _service.RequestLeaveAsync(
            employee.Id, LeaveType.Annual, Today.AddDays(5), Today.AddDays(9));

        Assert.That(request, Is.Null);
        Assert.That(error, Does.Contain("Ayrılmış"));
    }

    [Test]
    public async Task Iptal_edilen_izin_bakiyeyi_geri_verir()
    {
        var employee = await HireAsync();
        var (request, _) = await _service.RequestLeaveAsync(
            employee.Id, LeaveType.Annual, Today.AddDays(10), Today.AddDays(14));

        await _service.ApproveLeaveAsync(request!.Id);
        await _service.CancelLeaveAsync(request.Id);

        var balance = await _service.BalanceAsync(employee.Id);

        Assert.That(balance!.Used, Is.Zero);
    }

    [Test]
    public async Task Izinli_personel_listesi_tarihe_gore_doner()
    {
        var employee = await HireAsync();
        var (request, _) = await _service.RequestLeaveAsync(
            employee.Id, LeaveType.Annual, Today.AddDays(10), Today.AddDays(14));

        await _service.ApproveLeaveAsync(request!.Id);

        Assert.Multiple(async () =>
        {
            Assert.That(await _service.OnLeaveAsync(Today.AddDays(12)), Does.Contain(employee.Id));
            Assert.That(await _service.OnLeaveAsync(Today.AddDays(20)), Is.Empty);
        });
    }

    [Test]
    public async Task Onaylanmamis_izin_izinli_listesine_girmez()
    {
        var employee = await HireAsync();
        await _service.RequestLeaveAsync(employee.Id, LeaveType.Annual,
            Today.AddDays(10), Today.AddDays(14));

        Assert.That(await _service.OnLeaveAsync(Today.AddDays(12)), Is.Empty);
    }

    [Test]
    public async Task Ayrilmis_personel_bakiye_listesinde_gorunmez()
    {
        var employee = await HireAsync();
        await _service.TerminateAsync(employee.Id, Today, "İstifa");

        Assert.That(await _service.BalancesAsync(), Is.Empty);
    }

    [Test]
    public async Task Ayrilis_tarihi_iseden_once_reddedilir()
    {
        var employee = await HireAsync();

        var result = await _service.TerminateAsync(employee.Id, Hired.AddDays(-1), "Hatalı");

        Assert.That(result.Success, Is.False);
    }
}
