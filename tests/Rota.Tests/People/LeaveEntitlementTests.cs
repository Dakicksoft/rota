using Rota.Domain.Entities;
using Rota.Domain.People;

namespace Rota.Tests.People;

/// <summary>
/// Yıllık izin hakkı (İş Kanunu 53). Dilim sınırları sık karıştırılır: kanun "beş yıldan
/// fazla on beş yıldan az" der, yani tam beş yıl hâlâ ilk dilimdedir.
/// </summary>
[TestFixture]
public sealed class LeaveEntitlementTests
{
    private static readonly DateOnly Hired = new(2020, 3, 15);

    [Test]
    public void Bir_yil_dolmadan_hak_dogmaz()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LeaveEntitlement.AnnualDays(Hired, Hired.AddMonths(11)), Is.Zero);
            Assert.That(LeaveEntitlement.AnnualDays(Hired, Hired.AddDays(364)), Is.Zero);
        });
    }

    [Test]
    public void Bir_yil_dolunca_on_dort_gun_hak_dogar()
    {
        Assert.That(LeaveEntitlement.AnnualDays(Hired, Hired.AddYears(1)), Is.EqualTo(14));
    }

    [Test]
    public void Tam_bes_yil_hala_ilk_dilimdedir()
    {
        // "Beş yıldan fazla" — beşinci yılın kendisi 14 gündür.
        Assert.Multiple(() =>
        {
            Assert.That(LeaveEntitlement.AnnualDays(Hired, Hired.AddYears(5)), Is.EqualTo(14));
            Assert.That(LeaveEntitlement.AnnualDays(Hired, Hired.AddYears(6)), Is.EqualTo(20));
        });
    }

    [Test]
    public void On_besinci_yil_ust_dilime_girer()
    {
        // "On beş yıl ve daha fazla" — on beşinci yıl 26 gündür.
        Assert.Multiple(() =>
        {
            Assert.That(LeaveEntitlement.AnnualDays(Hired, Hired.AddYears(14)), Is.EqualTo(20));
            Assert.That(LeaveEntitlement.AnnualDays(Hired, Hired.AddYears(15)), Is.EqualTo(26));
        });
    }

    [Test]
    public void Elli_yas_ustunde_izin_yirmi_gunden_az_olamaz()
    {
        // Kıdemi iki yıl ama yaşı 52: 14 değil 20 gün.
        var birth = new DateOnly(1970, 1, 1);
        var asOf = new DateOnly(2022, 6, 1);

        Assert.That(LeaveEntitlement.AnnualDays(Hired, asOf, birth), Is.EqualTo(20));
    }

    [Test]
    public void On_sekiz_yas_altinda_izin_yirmi_gunden_az_olamaz()
    {
        var birth = new DateOnly(2005, 1, 1);
        var hired = new DateOnly(2021, 6, 1);
        var asOf = new DateOnly(2022, 6, 1);

        Assert.That(LeaveEntitlement.AnnualDays(hired, asOf, birth), Is.EqualTo(20));
    }

    [Test]
    public void Yas_istisnasi_ust_dilimi_dusurmez()
    {
        // 52 yaşında ve 16 yıllık kıdem: koruma 20 der ama hak zaten 26.
        var birth = new DateOnly(1970, 1, 1);
        var asOf = Hired.AddYears(16);

        Assert.That(LeaveEntitlement.AnnualDays(Hired, asOf, birth), Is.EqualTo(26));
    }

    [Test]
    public void Kidem_yil_donumunde_artar()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LeaveEntitlement.ServiceYears(Hired, new DateOnly(2023, 3, 14)), Is.EqualTo(2));
            Assert.That(LeaveEntitlement.ServiceYears(Hired, new DateOnly(2023, 3, 15)), Is.EqualTo(3));
        });
    }

    [Test]
    public void Ise_girmeden_once_kidem_sifirdir()
    {
        Assert.That(LeaveEntitlement.ServiceYears(Hired, Hired.AddDays(-1)), Is.Zero);
    }

    [Test]
    public void Birikmis_izin_her_yili_kendi_diliminden_alir()
    {
        // Altıncı yılın sonunda: beş yıl × 14 + bir yıl × 20 = 90 gün.
        var accrued = LeaveEntitlement.AccruedDays(Hired, Hired.AddYears(6));

        Assert.That(accrued, Is.EqualTo(5 * 14 + 20));
    }

    [Test]
    public void Birikmis_izin_gecmisi_ust_dilimden_hesaplamaz()
    {
        // On altıncı yıldaki biri geçmiş on beş yılını 26 günden almaz.
        var accrued = LeaveEntitlement.AccruedDays(Hired, Hired.AddYears(16));

        Assert.That(accrued, Is.EqualTo(5 * 14 + 9 * 20 + 2 * 26));
    }

    [Test]
    public void Sonraki_hak_tarihi_yil_donumudur()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LeaveEntitlement.NextAccrualOn(Hired, Hired.AddMonths(3)),
                Is.EqualTo(Hired.AddYears(1)), "ilk hak bir yıl sonra");
            Assert.That(LeaveEntitlement.NextAccrualOn(Hired, Hired.AddYears(3)),
                Is.EqualTo(Hired.AddYears(4)));
        });
    }
}

/// <summary>Personel kartı ve izin talebinin kuralları.</summary>
[TestFixture]
public sealed class EmployeeAndLeaveTests
{
    private static readonly DateOnly Hired = new(2020, 3, 15);
    private static readonly DateOnly Today = new(2026, 6, 15);

    private static Employee Employee(DateOnly? hiredOn = null, int carriedOver = 0) =>
        Rota.Domain.Entities.Employee.Create("PRS-0001", "Ahmet Yılmaz", hiredOn ?? Hired,
            75_000_00, carriedOverLeaveDays: carriedOver);

    [Test]
    public void Devreden_bakiye_birikmise_eklenir()
    {
        var employee = Employee(carriedOver: 5);

        Assert.That(employee.AccruedLeaveDays(Today),
            Is.EqualTo(5 + LeaveEntitlement.AccruedDays(Hired, Today)));
    }

    [Test]
    public void Ayrilan_personelin_izni_birikmeye_devam_etmez()
    {
        var employee = Employee();
        employee.Terminate(new DateOnly(2023, 3, 20), "İstifa");

        Assert.Multiple(() =>
        {
            Assert.That(employee.ServiceYears(Today), Is.EqualTo(3), "ayrılışta donar");
            Assert.That(employee.AccruedLeaveDays(Today),
                Is.EqualTo(LeaveEntitlement.AccruedDays(Hired, new DateOnly(2023, 3, 20))));
        });
    }

    [Test]
    public void Ayrilis_tarihi_iseden_once_olamaz()
    {
        var employee = Employee();

        Assert.That(employee.Terminate(Hired.AddDays(-1), "Hatalı"), Is.False);
    }

    [Test]
    public void Ayni_personel_iki_kez_ayrilamaz()
    {
        var employee = Employee();
        employee.Terminate(Today, "İstifa");

        Assert.That(employee.Terminate(Today, "İkinci"), Is.False);
    }

    [Test]
    public void Calisma_donemi_sorgulanabilir()
    {
        var employee = Employee();
        employee.Terminate(new DateOnly(2023, 6, 30), "İstifa");

        Assert.Multiple(() =>
        {
            Assert.That(employee.IsEmployedOn(new DateOnly(2022, 1, 1)), Is.True);
            Assert.That(employee.IsEmployedOn(new DateOnly(2023, 6, 30)), Is.True, "son gün dahil");
            Assert.That(employee.IsEmployedOn(new DateOnly(2023, 7, 1)), Is.False);
            Assert.That(employee.IsEmployedOn(Hired.AddDays(-1)), Is.False);
        });
    }

    [Test]
    public void Dogum_tarihi_iseden_sonra_olamaz()
    {
        Assert.Throws<ArgumentException>(() =>
            Rota.Domain.Entities.Employee.Create("PRS-1", "Hatalı", Hired, 0,
                birthDate: Hired.AddYears(1)));
    }

    // ── İzin talebi ─────────────────────────────────────────────────────────────

    [Test]
    public void Izin_gunu_tarih_araligini_asamaz()
    {
        Assert.Throws<ArgumentException>(() =>
            LeaveRequest.Create(Guid.NewGuid(), LeaveType.Annual, Today, Today.AddDays(2), 5));
    }

    [Test]
    public void Bitis_baslangictan_once_olamaz()
    {
        Assert.Throws<ArgumentException>(() =>
            LeaveRequest.Create(Guid.NewGuid(), LeaveType.Annual, Today, Today.AddDays(-1), 1));
    }

    [Test]
    public void Yalnizca_onaylanmis_yillik_izin_bakiyeden_duser()
    {
        var annual = LeaveRequest.Create(Guid.NewGuid(), LeaveType.Annual, Today, Today.AddDays(4), 5);
        var sick = LeaveRequest.Create(Guid.NewGuid(), LeaveType.Sick, Today, Today.AddDays(4), 5);

        annual.Approve(Guid.NewGuid(), DateTime.UtcNow);
        sick.Approve(Guid.NewGuid(), DateTime.UtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(annual.ConsumesBalance, Is.True);
            Assert.That(sick.ConsumesBalance, Is.False, "rapor bakiyeden düşmez");
        });
    }

    [Test]
    public void Onaylanmamis_izin_bakiyeden_dusmez()
    {
        var request = LeaveRequest.Create(Guid.NewGuid(), LeaveType.Annual, Today, Today.AddDays(4), 5);

        Assert.That(request.ConsumesBalance, Is.False);
    }

    [Test]
    public void Baslamis_izin_iptal_edilemez()
    {
        var request = LeaveRequest.Create(
            Guid.NewGuid(), LeaveType.Annual, Today.AddDays(-2), Today.AddDays(2), 5);

        request.Approve(Guid.NewGuid(), DateTime.UtcNow);

        Assert.That(request.Cancel(Today), Is.False);
    }

    [Test]
    public void Baslamamis_izin_iptal_edilebilir()
    {
        var request = LeaveRequest.Create(
            Guid.NewGuid(), LeaveType.Annual, Today.AddDays(3), Today.AddDays(7), 5);

        request.Approve(Guid.NewGuid(), DateTime.UtcNow);

        Assert.That(request.Cancel(Today), Is.True);
    }

    [Test]
    public void Reddedilen_talep_onaylanamaz()
    {
        var request = LeaveRequest.Create(Guid.NewGuid(), LeaveType.Annual, Today, Today.AddDays(4), 5);
        request.Reject(Guid.NewGuid(), DateTime.UtcNow, "Yoğun dönem");

        Assert.That(request.Approve(Guid.NewGuid(), DateTime.UtcNow), Is.False);
    }

    [Test]
    public void Izin_tarihi_kapsama_ve_cakisma_kontrolu()
    {
        var request = LeaveRequest.Create(
            Guid.NewGuid(), LeaveType.Annual, Today, Today.AddDays(4), 5);

        request.Approve(Guid.NewGuid(), DateTime.UtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(request.CoversDate(Today.AddDays(2)), Is.True);
            Assert.That(request.CoversDate(Today.AddDays(5)), Is.False);
            Assert.That(request.Overlaps(Today.AddDays(4), Today.AddDays(9)), Is.True, "sınır günü");
            Assert.That(request.Overlaps(Today.AddDays(5), Today.AddDays(9)), Is.False);
        });
    }
}
