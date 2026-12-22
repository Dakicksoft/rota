using Rota.Domain.People;

namespace Rota.Tests.People;

/// <summary>
/// İş günü hesabı ve resmî tatiller.
///
/// <para>İzin gün sayısı yalnızca hafta sonlarını atlıyordu. İş Kanunu 56'ya göre ulusal
/// bayram ve genel tatil günleri yıllık izin süresinden sayılmaz; sayılırsa çalışan her
/// bayramda birkaç gün izin hakkı kaybeder ve fark yıllar içinde birikir.</para>
/// </summary>
[TestFixture]
public sealed class WorkingDaysTests
{
    private static Dictionary<DateOnly, bool> Holidays(params (int Month, int Day, bool Half)[] days) =>
        days.ToDictionary(d => new DateOnly(2026, d.Month, d.Day), d => d.Half);

    [Test]
    public void Hafta_sonu_sayilmaz()
    {
        // 2026-05-18 pazartesi → 2026-05-24 pazar: 5 iş günü.
        Assert.That(
            WorkingDays.Between(new DateOnly(2026, 5, 18), new DateOnly(2026, 5, 24)),
            Is.EqualTo(5m));
    }

    [Test]
    public void Resmi_tatil_izinden_dusulmez()
    {
        // 19 Mayıs 2026 salı. Tatil sayılmazsa çalışan bir gün izin hakkı kaybeder.
        var withHoliday = WorkingDays.Between(
            new DateOnly(2026, 5, 18), new DateOnly(2026, 5, 22), Holidays((5, 19, false)));

        var withoutHoliday = WorkingDays.Between(
            new DateOnly(2026, 5, 18), new DateOnly(2026, 5, 22));

        Assert.Multiple(() =>
        {
            Assert.That(withoutHoliday, Is.EqualTo(5m));
            Assert.That(withHoliday, Is.EqualTo(4m));
        });
    }

    [Test]
    public void Arife_yarim_gun_sayilir()
    {
        var days = WorkingDays.Between(
            new DateOnly(2026, 10, 26), new DateOnly(2026, 10, 30),
            Holidays((10, 28, true), (10, 29, false)));

        // Pzt, Sal tam; Çar arife 0,5; Per tatil 0; Cum tam → 3,5
        Assert.That(days, Is.EqualTo(3.5m));
    }

    [Test]
    public void Hafta_sonuna_denk_gelen_tatil_iki_kez_dusulmez()
    {
        // 1 Mayıs 2026 cuma; 2-3 Mayıs hafta sonu. Hafta sonu zaten sayılmıyor.
        var days = WorkingDays.Between(
            new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 3), Holidays((5, 1, false)));

        Assert.That(days, Is.Zero);
    }

    [Test]
    public void Ters_aralik_sifir()
    {
        Assert.That(
            WorkingDays.Between(new DateOnly(2026, 5, 20), new DateOnly(2026, 5, 10)),
            Is.Zero);
    }

    [Test]
    public void Yuvarlama_calisan_lehine_degil_bakiye_lehine()
    {
        // 3,5 gün izin bakiyeden 4 gün düşer; yarım gün bakiye tutmuyoruz.
        var days = WorkingDays.BetweenRounded(
            new DateOnly(2026, 10, 26), new DateOnly(2026, 10, 30),
            Holidays((10, 28, true), (10, 29, false)));

        Assert.That(days, Is.EqualTo(4));
    }

    [Test]
    public void Sabit_bayramlar_tanimli()
    {
        var holidays = TurkishHolidays.ForYear(2026).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(holidays, Has.Count.EqualTo(8));
            Assert.That(holidays.Any(h => h.Date == new DateOnly(2026, 4, 23)), Is.True);
            Assert.That(holidays.Any(h => h.Date == new DateOnly(2026, 10, 29)), Is.True);
            Assert.That(holidays.Single(h => h.Date == new DateOnly(2026, 10, 28)).IsHalfDay, Is.True);
        });
    }

    [Test]
    public void Dini_bayramlar_hesaplanmaz()
    {
        // Hicrî takvime bağlı oldukları için tahmin edilemezler; elle girilirler.
        // Sabit listede yer almadıklarını doğrulamak, ileride birinin "hesaplayalım"
        // demesini engelleyen kayıt.
        Assert.That(
            TurkishHolidays.Fixed.Any(h => h.Name.Contains("Ramazan") || h.Name.Contains("Kurban")),
            Is.False);
    }
}

/// <summary>
/// Kıdem ve ihbar tazminatı.
///
/// <para>Kıdem tavanı her yıl değişir ve parametre olarak verilir; koda gömülü bir tavan,
/// tavan değiştiği anda tüm hesapları sessizce yanlışa çevirirdi.</para>
/// </summary>
[TestFixture]
public sealed class SeveranceCalculatorTests
{
    private const long DailyWage = 2_000_00;      // 60.000 TL/ay
    private const decimal StampDuty = 0.00759m;

    [Test]
    public void Tam_bir_yil_otuz_gunluk_ucret()
    {
        var result = SeveranceCalculator.Severance(
            new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), DailyWage, 0, StampDuty);

        // 365 gün hizmet → tam 30 günlük ücret.
        Assert.That(result.Gross, Is.EqualTo(DailyWage * 30));
    }

    [Test]
    public void Bir_yildan_az_kidem_tazminat_dogurmaz()
    {
        var result = SeveranceCalculator.Severance(
            new DateOnly(2025, 6, 1), new DateOnly(2025, 12, 31), DailyWage, 0, StampDuty);

        Assert.That(result.Gross, Is.Zero);
    }

    [Test]
    public void Artan_gunler_orantili_hesaplanir()
    {
        // Küsuratı atmak çalışan aleyhine olurdu.
        var oneYear = SeveranceCalculator.Severance(
            new DateOnly(2024, 1, 1), new DateOnly(2024, 12, 30), DailyWage, 0, StampDuty);

        var oneAndHalf = SeveranceCalculator.Severance(
            new DateOnly(2024, 1, 1), new DateOnly(2025, 6, 30), DailyWage, 0, StampDuty);

        Assert.That(oneAndHalf.Gross, Is.GreaterThan(oneYear.Gross));
    }

    [Test]
    public void Kidem_tavani_uygulanir()
    {
        // Tavan 30 günlük tutara uygulanır: 45.000 TL tavan, 60.000 TL'lik ücreti keser.
        var capped = SeveranceCalculator.Severance(
            new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), DailyWage,
            ceilingPerYear: 45_000_00, StampDuty);

        Assert.Multiple(() =>
        {
            Assert.That(capped.CappedDailyWage, Is.EqualTo(1_500_00));
            Assert.That(capped.Gross, Is.EqualTo(45_000_00));
        });
    }

    [Test]
    public void Tavan_sifirsa_uygulanmaz()
    {
        // Sıfır "tavan yok" demek; tavanın sıfır sanılması tazminatı sıfırlardı.
        var result = SeveranceCalculator.Severance(
            new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), DailyWage, 0, StampDuty);

        Assert.That(result.Gross, Is.EqualTo(DailyWage * 30));
    }

    [Test]
    public void Kidemde_tek_kesinti_damga_vergisi()
    {
        var result = SeveranceCalculator.Severance(
            new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), DailyWage, 0, StampDuty);

        var expectedStamp = (long)Math.Round(result.Gross * StampDuty, MidpointRounding.AwayFromZero);

        Assert.Multiple(() =>
        {
            Assert.That(result.StampDuty, Is.EqualTo(expectedStamp));
            Assert.That(result.Net, Is.EqualTo(result.Gross - expectedStamp),
                "kıdemde gelir vergisi ve SGK primi kesilmez");
        });
    }

    [TestCase(2025, 11, 1, 2, Description = "2 ay — 6 aydan az")]
    [TestCase(2025, 8, 1, 2, Description = "5 ay — 6 aydan az")]
    [TestCase(2025, 3, 1, 4, Description = "10 ay — 6–18 ay arası")]
    [TestCase(2024, 1, 1, 6)]
    [TestCase(2020, 1, 1, 8)]
    public void Ihbar_suresi_kideme_gore(int year, int month, int day, int expectedWeeks)
    {
        var weeks = SeveranceCalculator.NoticeWeeks(
            new DateOnly(year, month, day), new DateOnly(2026, 1, 1));

        Assert.That(weeks, Is.EqualTo(expectedWeeks));
    }

    [Test]
    public void Ihbar_tazminati_hafta_uzerinden()
    {
        var notice = SeveranceCalculator.NoticePay(
            new DateOnly(2020, 1, 1), new DateOnly(2026, 1, 1), DailyWage);

        Assert.Multiple(() =>
        {
            Assert.That(notice.Weeks, Is.EqualTo(8));
            Assert.That(notice.Days, Is.EqualTo(56));
            Assert.That(notice.Gross, Is.EqualTo(DailyWage * 56));
        });
    }

    [Test]
    public void Giydirilmis_ucret_yan_odemeleri_icerir()
    {
        // Yalnızca çıplak ücretten hesaplamak tazminatı olduğundan düşük çıkarır.
        var bare = SeveranceCalculator.DailyWage(60_000_00);
        var dressed = SeveranceCalculator.DailyWage(60_000_00, 6_000_00);

        Assert.Multiple(() =>
        {
            Assert.That(bare, Is.EqualTo(2_000_00));
            Assert.That(dressed, Is.EqualTo(2_200_00));
        });
    }

    [Test]
    public void Cikis_gunu_hizmete_dahil()
    {
        var result = SeveranceCalculator.Severance(
            new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), DailyWage, 0, StampDuty);

        Assert.That(result.ServiceDays, Is.EqualTo(365));
    }
}

/// <summary>
/// MUHSGK veri seti.
///
/// <para>Bordro üretiliyordu ama beyanname için gereken veri hiçbir yerde toplanmıyordu.
/// Doğrulama, bildirim reddedilmeden önce eksikleri yakalamak için.</para>
/// </summary>
[TestFixture]
public sealed class MuhsgkDeclarationTests
{
    private const string ValidTckn = "10000000146";
    private const string ValidVkn = "1234567808";

    private static MuhsgkLine Line(
        string tckn = ValidTckn, string name = "Ahmet Yılmaz", int days = 30) =>
        new(tckn, name, days, 60_000_00, 45_000_00, 6_000_00, 455_00, 9_000_00, 13_500_00);

    private static MuhsgkDeclaration Declaration(params MuhsgkLine[] lines) =>
        new(2026, 6, ValidVkn, "Rota Lojistik A.Ş.", lines);

    [Test]
    public void Toplamlar_satirlardan_hesaplanir()
    {
        var declaration = Declaration(Line(), Line("29511490202", "Ayşe Demir"));

        Assert.Multiple(() =>
        {
            Assert.That(declaration.Headcount, Is.EqualTo(2));
            Assert.That(declaration.TotalDays, Is.EqualTo(60));
            Assert.That(declaration.TotalEarningsBase, Is.EqualTo(120_000_00));
            Assert.That(declaration.TotalWithholdingTax, Is.EqualTo(12_910_00));
            Assert.That(declaration.TotalPremium, Is.EqualTo(45_000_00));
        });
    }

    [Test]
    public void Gecerli_bildirim_hatasiz()
    {
        Assert.That(Declaration(Line()).Validate(), Is.Empty);
    }

    [Test]
    public void Gecersiz_tckn_yakalanir()
    {
        var errors = Declaration(Line(tckn: "12345678901")).Validate();

        Assert.That(errors, Has.Some.Contains("TC kimlik"));
    }

    [Test]
    public void Mukerrer_kisi_yakalanir()
    {
        // SGK tarafında mükerrer hizmet kaydı doğururdu.
        var errors = Declaration(Line(), Line()).Validate();

        Assert.That(errors, Has.Some.Contains("birden fazla"));
    }

    [Test]
    public void Gecersiz_gun_sayisi_yakalanir()
    {
        Assert.That(Declaration(Line(days: 45)).Validate(), Has.Some.Contains("gün sayısı"));
    }

    [Test]
    public void Isveren_vkn_dogrulanir()
    {
        var declaration = new MuhsgkDeclaration(2026, 6, "1111111111", "Rota", [Line()]);

        Assert.That(declaration.Validate(), Has.Some.Contains("vergi kimlik"));
    }

    [Test]
    public void Bos_bildirim_reddedilir()
    {
        Assert.That(Declaration().Validate(), Has.Some.Contains("çalışan yok"));
    }

    [Test]
    public void Csv_basligi_ve_satiri_uretir()
    {
        var csv = Declaration(Line()).ToCsv();
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Multiple(() =>
        {
            Assert.That(lines[0], Does.StartWith("TCKimlikNo;AdSoyad;PrimGunSayisi"));
            Assert.That(lines[1], Does.StartWith($"{ValidTckn};Ahmet Yılmaz;30;"));
            // Türkçe Excel virgülü ondalık ayracı sayar; ayraç noktalı virgül olmalı.
            Assert.That(lines[1], Does.Contain("60000,00"), "ondalık ayracı virgül olmalı");
        });
    }
}
