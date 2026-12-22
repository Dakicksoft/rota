using Rota.Domain.Compliance;

namespace Rota.Tests.Compliance;

/// <summary>
/// AETR / 561-2006 kuralları. Sınırların yanlış hesaplanması ya cezaya ya da sürücünün
/// haksız yere bekletilmesine yol açar; her kural ayrı ayrı doğrulanır.
/// </summary>
[TestFixture]
public sealed class DrivingHoursTests
{
    // Pazartesi 06:00 — takvim haftasının başı sınır hesabını etkiler.
    private static readonly DateTime Monday = new(2026, 6, 8, 6, 0, 0, DateTimeKind.Utc);
    private static readonly Guid DriverId = Guid.CreateVersion7();

    private sealed class Timeline
    {
        private DateTime _cursor;
        public List<DutySegment> Segments { get; } = [];

        public Timeline(DateTime start) => _cursor = start;

        public Timeline Add(DutyActivity activity, int minutes)
        {
            Segments.Add(new DutySegment(activity, _cursor, _cursor.AddMinutes(minutes)));
            _cursor = _cursor.AddMinutes(minutes);
            return this;
        }

        public Timeline Drive(int minutes) => Add(DutyActivity.Driving, minutes);
        public Timeline Rest(int minutes) => Add(DutyActivity.Rest, minutes);
        public Timeline Work(int minutes) => Add(DutyActivity.OtherWork, minutes);

        public DateTime Now => _cursor;
    }

    private static DrivingHoursStatus Evaluate(Timeline timeline) =>
        DrivingHours.Evaluate(DriverId, timeline.Segments, timeline.Now);

    // ── Kesintisiz sürüş ve mola ────────────────────────────────────────────────

    [Test]
    public void Dort_bucuk_saat_sonra_mola_zorunlu()
    {
        var status = Evaluate(new Timeline(Monday).Drive(270));

        Assert.Multiple(() =>
        {
            Assert.That(status.BreakDue, Is.True);
            Assert.That(status.CanDrive, Is.False);
            Assert.That(status.BlockReason, Does.Contain("45 dakikalık mola"));
        });
    }

    [Test]
    public void Sinirin_altinda_surus_engellenmez()
    {
        var status = Evaluate(new Timeline(Monday).Drive(269));

        Assert.Multiple(() =>
        {
            Assert.That(status.BreakDue, Is.False);
            Assert.That(status.CanDrive, Is.True);
            Assert.That(status.MinutesUntilBreak, Is.EqualTo(1));
        });
    }

    [Test]
    public void Kirk_bes_dakikalik_mola_sayaci_sifirlar()
    {
        var status = Evaluate(new Timeline(Monday).Drive(270).Rest(45).Drive(60));

        Assert.Multiple(() =>
        {
            Assert.That(status.ContinuousDrivingMinutes, Is.EqualTo(60));
            Assert.That(status.BreakDue, Is.False);
        });
    }

    [Test]
    public void On_bes_arti_otuz_bolunmus_mola_gecerlidir()
    {
        // Kural bu sıraya izin verir: önce en az 15, sonra en az 30 dakika.
        var status = Evaluate(new Timeline(Monday)
            .Drive(120).Rest(15).Drive(150).Rest(30).Drive(60));

        Assert.Multiple(() =>
        {
            Assert.That(status.ContinuousDrivingMinutes, Is.EqualTo(60));
            Assert.That(status.BreakDue, Is.False);
        });
    }

    [Test]
    public void Otuz_arti_on_bes_sirasi_gecerli_degildir()
    {
        // Kural 15 sonra 30 der. Ters sırada 30 dakika yalnızca ilk parça sayılır,
        // ardından gelen 15 dakika ikinci parçayı tamamlamaz; sayaç sıfırlanmaz.
        var status = Evaluate(new Timeline(Monday)
            .Drive(120).Rest(30).Drive(120).Rest(15).Drive(60));

        Assert.Multiple(() =>
        {
            Assert.That(status.ContinuousDrivingMinutes, Is.EqualTo(300));
            Assert.That(status.BreakDue, Is.True);
            Assert.That(status.Violations.Any(v => v.Code == "continuous-driving"), Is.True);
        });
    }

    [Test]
    public void On_bes_dakikadan_kisa_duraklama_mola_sayilmaz()
    {
        var status = Evaluate(new Timeline(Monday).Drive(200).Rest(10).Drive(80));

        Assert.Multiple(() =>
        {
            Assert.That(status.ContinuousDrivingMinutes, Is.EqualTo(280));
            Assert.That(status.BreakDue, Is.True);
        });
    }

    [Test]
    public void Surus_disi_calisma_molanin_yerini_tutmaz()
    {
        // Yükleme yapmak dinlenmek değildir; sayaç durmaz ama sürüş de eklenmez.
        var status = Evaluate(new Timeline(Monday).Drive(240).Work(60).Drive(40));

        Assert.Multiple(() =>
        {
            Assert.That(status.ContinuousDrivingMinutes, Is.EqualTo(280));
            Assert.That(status.BreakDue, Is.True);
        });
    }

    // ── Süren mola ──────────────────────────────────────────────────────────────
    // Ekrandaki geri sayımın kaynağı. Sürücü molaya geçtiğinde engel 45 dakika boyunca
    // sürüyor; bu alanlar olmadan uygulama ona yalnızca "sürüşe devam edilemez" diyor ve
    // molasının işlemediğini sandırıyordu.

    [Test]
    public void Suren_mola_geri_sayimi_gosterir()
    {
        var status = Evaluate(new Timeline(Monday).Drive(270).Rest(13));

        Assert.Multiple(() =>
        {
            Assert.That(status.IsResting, Is.True);
            Assert.That(status.RestingMinutes, Is.EqualTo(13));
            Assert.That(status.BreakDue, Is.True);
            Assert.That(status.MinutesUntilBreakEnds, Is.EqualTo(32));
        });
    }

    [Test]
    public void Mola_dolunca_geri_sayim_biter_ve_engel_kalkar()
    {
        var status = Evaluate(new Timeline(Monday).Drive(270).Rest(45));

        Assert.Multiple(() =>
        {
            Assert.That(status.CanDrive, Is.True);
            Assert.That(status.MinutesUntilBreakEnds, Is.EqualTo(0));
        });
    }

    [Test]
    public void Direksiyondaki_surucu_molada_sayilmaz()
    {
        // Molası biten ve yola devam eden sürücü: zaman çizgisinin sonu sürüş.
        var status = Evaluate(new Timeline(Monday).Drive(120).Rest(45).Drive(60));

        Assert.Multiple(() =>
        {
            Assert.That(status.IsResting, Is.False);
            Assert.That(status.RestingMinutes, Is.EqualTo(0));
        });
    }

    // ── Günlük sınır ────────────────────────────────────────────────────────────

    [Test]
    public void Gun_takvimle_degil_dinlenmeyle_baslar()
    {
        // Gece 23:00'te başlayan sefer ertesi güne sarkar ama tek bir gündür.
        var evening = new DateTime(2026, 6, 8, 23, 0, 0, DateTimeKind.Utc);
        var status = Evaluate(new Timeline(evening).Drive(240).Rest(45).Drive(240));

        Assert.That(status.ShiftDrivingMinutes, Is.EqualTo(480),
            "gece yarısı vardiyayı bölmez");
    }

    [Test]
    public void Dokuz_saatlik_dinlenme_yeni_gun_baslatir()
    {
        var status = Evaluate(new Timeline(Monday)
            .Drive(270).Rest(45).Drive(240)
            .Rest(540)
            .Drive(120));

        Assert.That(status.ShiftDrivingMinutes, Is.EqualTo(120));
    }

    [Test]
    public void Dokuz_saatten_kisa_duraklama_gunu_bitirmez()
    {
        var status = Evaluate(new Timeline(Monday)
            .Drive(270).Rest(480).Drive(120));

        Assert.That(status.ShiftDrivingMinutes, Is.EqualTo(390),
            "8 saat dinlenme günlük dinlenme sayılmaz");
    }

    [Test]
    public void Gunluk_sinir_dolunca_surus_durur()
    {
        var status = Evaluate(new Timeline(Monday)
            .Drive(270).Rest(45).Drive(270).Rest(45).Drive(60));

        Assert.Multiple(() =>
        {
            Assert.That(status.ShiftDrivingMinutes, Is.EqualTo(600));
            Assert.That(status.CanDrive, Is.False);
            Assert.That(status.BlockReason, Does.Contain("Günlük"));
        });
    }

    [Test]
    public void Haftada_iki_kez_on_saate_cikilabilir()
    {
        var timeline = new Timeline(Monday);

        // İki kez 10 saatlik gün.
        for (var day = 0; day < 2; day++)
            timeline.Drive(270).Rest(45).Drive(270).Rest(45).Drive(60).Rest(540);

        var status = Evaluate(timeline.Drive(60));

        Assert.Multiple(() =>
        {
            Assert.That(status.ExtendedDaysThisWeek, Is.EqualTo(2));
            Assert.That(status.DailyLimitMinutes, Is.EqualTo(540),
                "hak dolunca sınır 9 saate iner");
        });
    }

    [Test]
    public void Uzatma_hakki_varken_sinir_on_saattir()
    {
        var status = Evaluate(new Timeline(Monday).Drive(120));

        Assert.That(status.DailyLimitMinutes, Is.EqualTo(600));
    }

    [Test]
    public void Ikinci_uzatma_gununde_dokuz_saat_asilinca_surus_durmaz()
    {
        var timeline = new Timeline(Monday);

        // Haftanın ilk uzatma günü: 10 saat sürüş, ardından günlük dinlenme.
        timeline.Drive(270).Rest(45).Drive(270).Rest(45).Drive(60).Rest(540);

        // İkinci uzatma günü, 9 saat 10 dakika sürüşte. Sürücünün bu gün de 10 saate
        // hakkı var; hakkı tüketen gün henüz kapanmadı.
        var status = Evaluate(timeline.Drive(270).Rest(45).Drive(270).Rest(45).Drive(10));

        Assert.Multiple(() =>
        {
            Assert.That(status.ShiftDrivingMinutes, Is.EqualTo(550));
            Assert.That(status.DailyLimitMinutes, Is.EqualTo(600),
                "ikinci uzatma günü kendi hakkını tüketmiş sayılmamalı");
            Assert.That(status.CanDrive, Is.True);
            Assert.That(status.Violations.Any(v => v.Code == "daily-driving"), Is.False,
                "hak dahilindeki sürüş ihlal üretmemeli");
        });
    }

    [Test]
    public void Ikinci_uzatma_gunu_on_saatte_yine_durur()
    {
        var timeline = new Timeline(Monday);

        timeline.Drive(270).Rest(45).Drive(270).Rest(45).Drive(60).Rest(540);

        var status = Evaluate(timeline.Drive(270).Rest(45).Drive(270).Rest(45).Drive(60));

        Assert.Multiple(() =>
        {
            Assert.That(status.ShiftDrivingMinutes, Is.EqualTo(600));
            Assert.That(status.CanDrive, Is.False, "10 saat dolunca durmalı");
            Assert.That(status.ExtendedDaysThisWeek, Is.EqualTo(2),
                "süren gün de ekranda uzatma olarak görünür");
        });
    }

    [Test]
    public void Pazardan_sarkan_vardiya_yeni_haftanin_hakkini_yemez()
    {
        // Pazar 20:00'de yola çıkıp pazartesi 07:00'de biten vardiya: 10 saat sürüş.
        // Vardiyanın büyük bölümü pazartesiye düşüyor ama uzatma pazarın hakkıdır.
        var sunday = Monday.AddDays(-1).Date.AddHours(20);

        var timeline = new Timeline(sunday)
            .Drive(270).Rest(45).Drive(270).Rest(45).Drive(60);

        // Günlük dinlenme, ardından pazartesi içinde yeni bir vardiya.
        timeline.Rest(660).Drive(120);

        var status = Evaluate(timeline);

        Assert.Multiple(() =>
        {
            Assert.That(status.ExtendedDaysThisWeek, Is.Zero,
                "uzatma pazara ait; yeni haftada kullanılmadı");
            Assert.That(status.DailyLimitMinutes, Is.EqualTo(600),
                "pazartesinin iki uzatma hakkı duruyor");
            Assert.That(status.CanDrive, Is.True);
        });
    }

    [Test]
    public void Pazardan_sarkan_vardiya_pazarin_hakkini_kullanir()
    {
        // Aynı vardiya, henüz sürüyor: pazartesi sabahı 9 saati aşmış durumda. Hak
        // pazarın hakkı olduğu için hafta değişimi ona fazladan uzatma kazandırmamalı —
        // ama pazarda hak dolmadığı sürece 10 saate çıkabilmeli.
        var sunday = Monday.AddDays(-1).Date.AddHours(20);

        var status = Evaluate(new Timeline(sunday)
            .Drive(270).Rest(45).Drive(270).Rest(45).Drive(10));

        Assert.Multiple(() =>
        {
            Assert.That(status.ShiftDrivingMinutes, Is.EqualTo(550));
            Assert.That(status.DailyLimitMinutes, Is.EqualTo(600));
            Assert.That(status.CanDrive, Is.True);
            Assert.That(status.Violations.Any(v => v.Code == "daily-driving"), Is.False);
        });
    }

    [Test]
    public void Pazarda_hak_dolduysa_sarkan_vardiya_on_saate_cikamaz()
    {
        // Pazar öncesi iki uzatma günü tamamlanmış; hafta değişimi hakkı tazelememeli,
        // çünkü süren vardiya hâlâ o haftaya ait.
        var weekStart = Monday.AddDays(-7);
        var timeline = new Timeline(weekStart);

        for (var day = 0; day < 2; day++)
            timeline.Drive(270).Rest(45).Drive(270).Rest(45).Drive(60).Rest(660);

        // Pazar akşamı başlayıp pazartesiye sarkan vardiya.
        var status = Evaluate(timeline.Rest(2_000).Drive(300));

        Assert.Multiple(() =>
        {
            Assert.That(status.DailyLimitMinutes, Is.EqualTo(540),
                "vardiya geçen haftaya ait ve o haftanın hakkı dolmuştu");
            Assert.That(status.CanDrive, Is.False);
        });
    }

    // ── Haftalık ve iki haftalık sınır ──────────────────────────────────────────

    [Test]
    public void Haftalik_elli_alti_saat_sinirlanir()
    {
        var timeline = new Timeline(Monday);

        // Altı gün × 9s 30dk ≈ 57 saat.
        for (var day = 0; day < 6; day++)
            timeline.Drive(270).Rest(45).Drive(300).Rest(540);

        var status = Evaluate(timeline);

        Assert.Multiple(() =>
        {
            Assert.That(status.WeeklyDrivingMinutes, Is.GreaterThan(DrivingHours.MaxWeeklyDrivingMinutes));
            Assert.That(status.Violations.Any(v => v.Code == "weekly-driving"), Is.True);
        });
    }

    [Test]
    public void Onceki_haftanin_surusu_bu_haftaya_sayilmaz()
    {
        // Pazar günü yapılan sürüş yeni haftanın sınırını tüketmemeli.
        var sunday = Monday.AddDays(-1);
        var segments = new List<DutySegment>
        {
            new(DutyActivity.Driving, sunday, sunday.AddHours(8)),
            new(DutyActivity.Rest, sunday.AddHours(8), Monday),
            new(DutyActivity.Driving, Monday, Monday.AddHours(2)),
        };

        var status = DrivingHours.Evaluate(DriverId, segments, Monday.AddHours(2));

        Assert.Multiple(() =>
        {
            Assert.That(status.WeeklyDrivingMinutes, Is.EqualTo(120));
            Assert.That(status.FortnightDrivingMinutes, Is.EqualTo(600), "geçen hafta dahil");
        });
    }

    [Test]
    public void Hafta_pazartesi_sabahi_baslar()
    {
        var wednesday = new DateTime(2026, 6, 10, 15, 30, 0, DateTimeKind.Utc);

        Assert.That(DrivingHours.StartOfWeek(wednesday),
            Is.EqualTo(new DateTime(2026, 6, 8, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void Hafta_basi_saat_dilimine_gore_kayabilir()
    {
        var wednesday = new DateTime(2026, 6, 10, 9, 0, 0, DateTimeKind.Utc);

        // +3 verildiğinde hafta yerel saatle pazartesi 00:00'da, yani UTC'de pazar
        // 21:00'de başlar. Takograf UTC yazdığı için varsayılan sıfır.
        Assert.That(DrivingHours.StartOfWeek(wednesday, TimeSpan.FromHours(3)),
            Is.EqualTo(new DateTime(2026, 6, 7, 21, 0, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void Hafta_basi_tam_sinirda_ileri_kaymaz()
    {
        // Yerel pazartesi 00:00 (UTC pazar 21:00) haftanın ilk anıdır; bir önceki
        // haftaya düşmemeli.
        var boundary = new DateTime(2026, 6, 7, 21, 0, 0, DateTimeKind.Utc);

        Assert.That(DrivingHours.StartOfWeek(boundary, TimeSpan.FromHours(3)),
            Is.EqualTo(boundary));
    }

    // ── İhlal tespiti ───────────────────────────────────────────────────────────

    [Test]
    public void Kesintisiz_surus_asimi_ihlal_uretir()
    {
        var status = Evaluate(new Timeline(Monday).Drive(300));

        Assert.That(status.Violations.Any(v => v.Code == "continuous-driving"), Is.True);
    }

    [Test]
    public void Gunluk_asim_ihlal_uretir()
    {
        var status = Evaluate(new Timeline(Monday)
            .Drive(270).Rest(45).Drive(270).Rest(45).Drive(120));

        Assert.That(status.Violations.Any(v => v.Code == "daily-driving"), Is.True);
    }

    [Test]
    public void Azaltilmis_dinlenme_hakki_asilirsa_ihlal_uretir()
    {
        var timeline = new Timeline(Monday);

        // Dört gün üst üste 9 saatlik (azaltılmış) dinlenme — hak üçtür.
        for (var day = 0; day < 4; day++) timeline.Drive(240).Rest(540);

        var status = Evaluate(timeline);

        Assert.That(status.Violations.Any(v => v.Code == "reduced-rest"), Is.True);
    }

    [Test]
    public void On_bir_saatlik_dinlenme_hakki_tuketmez()
    {
        var timeline = new Timeline(Monday);
        for (var day = 0; day < 4; day++) timeline.Drive(240).Rest(660);

        var status = Evaluate(timeline);

        Assert.That(status.Violations.Any(v => v.Code == "reduced-rest"), Is.False);
    }

    // ── Günlük ve haftalık dinlenme ─────────────────────────────────────────────

    [Test]
    public void Yirmi_dort_saat_dinlenmeden_dolarsa_ihlal_uretir()
    {
        // Sürüş sınırları içinde kalan ama dinlenmeden 25 saat geçiren vardiya: sürüş
        // hakkı bitmese de 24 saatlik dönem dinlenmeyle kapanmak zorunda.
        var timeline = new Timeline(Monday)
            .Drive(270).Rest(45).Work(600).Drive(180).Work(405);

        var status = Evaluate(timeline);

        Assert.Multiple(() =>
        {
            Assert.That(status.DutyWindowMinutes, Is.GreaterThan(DrivingHours.DailyRestWindowMinutes));
            Assert.That(status.DailyRestDue, Is.True);
            Assert.That(status.Violations.Any(v => v.Code == "daily-rest"), Is.True);
            Assert.That(status.CanDrive, Is.False);
            Assert.That(status.BlockReason, Does.Contain("24 saatlik dönem"));
        });
    }

    [Test]
    public void Gunluk_dinlenme_penceresi_dinlenmeyle_sifirlanir()
    {
        var status = Evaluate(new Timeline(Monday)
            .Drive(270).Rest(45).Work(600).Drive(180).Work(405).Rest(660).Drive(60));

        Assert.Multiple(() =>
        {
            Assert.That(status.DutyWindowMinutes, Is.EqualTo(60), "pencere dinlenmenin bitiminde başlar");
            Assert.That(status.DailyRestDue, Is.False);
            Assert.That(status.Violations.Any(v => v.Code == "daily-rest"), Is.False);
        });
    }

    [Test]
    public void Alti_gunden_uzun_sure_haftalik_dinlenmesiz_kalinamaz()
    {
        var timeline = new Timeline(Monday);

        // Yedi gün üst üste çalışma + günlük dinlenme; hiç 24 saatlik dinlenme yok.
        for (var day = 0; day < 7; day++) timeline.Drive(240).Rest(660).Work(540);

        var status = Evaluate(timeline);

        Assert.That(status.Violations.Any(v => v.Code == "weekly-rest"), Is.True);
    }

    [TestCase(8_640, "6 gün")]
    [TestCase(9_360, "6 gün 12 saat")]
    [TestCase(10_020, "6 gün 23 saat")]
    public void Gun_bicimi_saati_de_yazar(int minutes, string expected)
    {
        // Yalnızca tam günü yazmak "6 gün geçti — sınır 6 gün" gibi kendi kendisiyle
        // çelişen bir ihlal metni üretiyordu.
        Assert.That(DrivingHours.FormatDays(minutes), Is.EqualTo(expected));
    }

    [Test]
    public void Haftalik_dinlenme_ihlali_asimi_okunur_yazar()
    {
        var timeline = new Timeline(Monday);

        for (var day = 0; day < 7; day++) timeline.Drive(240).Rest(660).Work(540);

        var violation = Evaluate(timeline).Violations.Single(v => v.Code == "weekly-rest");

        Assert.That(violation.Description, Does.Not.Contain("6 gün geçti"),
            "aşım tam güne yuvarlanıp sınırla aynı görünmemeli");
        Assert.That(violation.Description, Does.Contain("sınır 6 gün"));
    }

    [Test]
    public void Haftalik_dinlenme_alindiysa_ihlal_yoktur()
    {
        var timeline = new Timeline(Monday);

        for (var day = 0; day < 3; day++) timeline.Drive(240).Rest(660).Work(540);

        // 45 saatlik haftalık dinlenme.
        timeline.Rest(2_700);

        for (var day = 0; day < 3; day++) timeline.Drive(240).Rest(660).Work(540);

        var status = Evaluate(timeline);

        Assert.That(status.Violations.Any(v => v.Code == "weekly-rest"), Is.False);
    }

    // ── Kayıt boşlukları ────────────────────────────────────────────────────────

    [Test]
    public void Kayit_bosluğu_gunluk_dinlenme_sayilir()
    {
        // Mobil uygulama her anı yazmaz: sürücü akşam işi bırakıp sabah döndüğünde
        // arada kayıt olmaz. Boşluk dinlenme sayılmazsa iki günün sürüşü tek vardiyaya
        // yığılır ve olmayan bir günlük sınır aşımı üretilir.
        var segments = new List<DutySegment>
        {
            new(DutyActivity.Driving, Monday, Monday.AddHours(8)),
            new(DutyActivity.Driving, Monday.AddHours(22), Monday.AddHours(28)),
        };

        var status = DrivingHours.Evaluate(DriverId, segments, Monday.AddHours(28));

        Assert.Multiple(() =>
        {
            Assert.That(status.ShiftDrivingMinutes, Is.EqualTo(360), "yalnızca ikinci gün");
            Assert.That(status.Violations.Any(v => v.Code == "daily-driving"), Is.False);
            Assert.That(status.WeeklyDrivingMinutes, Is.EqualTo(840), "hafta ikisini de sayar");
        });
    }

    [Test]
    public void Kisa_bosluk_mola_sayilmaz()
    {
        // Yarım saatlik kayıt boşluğu mola diye kredilendirilseydi verilmemiş bir mola
        // verilmiş sayılır ve gerçek ihlal gizlenirdi.
        var segments = new List<DutySegment>
        {
            new(DutyActivity.Driving, Monday, Monday.AddMinutes(200)),
            new(DutyActivity.Driving, Monday.AddMinutes(230), Monday.AddMinutes(330)),
        };

        var status = DrivingHours.Evaluate(DriverId, segments, Monday.AddMinutes(330));

        Assert.That(status.ContinuousDrivingMinutes, Is.EqualTo(300));
        Assert.That(status.BreakDue, Is.True);
    }

    [Test]
    public void Kaydi_kapanmis_surucu_ayni_vardiyada_kalmaz()
    {
        // Ekrandaki "92 saat kesintisiz sürüş" tam olarak buydu: kaydı günler önce
        // biten sürücü hâlâ aynı vardiyada sayılıyordu.
        var segments = new List<DutySegment>
        {
            new(DutyActivity.Driving, Monday, Monday.AddHours(4)),
        };

        var status = DrivingHours.Evaluate(DriverId, segments, Monday.AddDays(3));

        Assert.Multiple(() =>
        {
            Assert.That(status.ShiftDrivingMinutes, Is.Zero);
            Assert.That(status.ContinuousDrivingMinutes, Is.Zero);
            Assert.That(status.DailyRestDue, Is.False);
            Assert.That(status.CanDrive, Is.True);
        });
    }

    [Test]
    public void Kalan_sure_haftalik_sinira_da_bakar()
    {
        var timeline = new Timeline(Monday);

        // Haftalık kotanın son bir saati: mola ve günlük sınıra saatlerce süre var ama
        // sürülebilecek gerçek süre bir saat. Yalnızca ikisine bakan hesap yanıltırdı.
        for (var day = 0; day < 6; day++)
            timeline.Drive(270).Rest(45).Drive(270).Rest(540);

        var status = Evaluate(timeline.Drive(60));

        Assert.Multiple(() =>
        {
            Assert.That(status.CanDrive, Is.True);
            Assert.That(status.MinutesRemaining, Is.EqualTo(status.MinutesUntilWeeklyLimit),
                "en dar sınır haftalık kota");
            Assert.That(status.MinutesRemaining, Is.LessThan(status.MinutesUntilBreak));
            Assert.That(status.MinutesRemaining, Is.LessThan(status.MinutesUntilDailyLimit));
        });
    }

    [Test]
    public void Kalan_sure_gunluk_dinlenme_penceresine_de_bakar()
    {
        // 23 saatlik vardiya: sürüş hakkı var ama 24 saatlik dönem bir saat sonra doluyor.
        var status = Evaluate(new Timeline(Monday).Drive(240).Rest(45).Work(1_095));

        Assert.Multiple(() =>
        {
            Assert.That(status.CanDrive, Is.True);
            Assert.That(status.MinutesRemaining, Is.EqualTo(60));
            Assert.That(status.AvailableUntil, Is.EqualTo(Monday.AddMinutes(1_440)));
        });
    }

    [Test]
    public void Temiz_kayitta_ihlal_yoktur()
    {
        var status = Evaluate(new Timeline(Monday).Drive(240).Rest(45).Drive(180));

        Assert.Multiple(() =>
        {
            Assert.That(status.Violations, Is.Empty);
            Assert.That(status.CanDrive, Is.True);
        });
    }

    [Test]
    public void Kayitsiz_surucu_tam_haklarla_baslar()
    {
        var status = DrivingHours.Evaluate(DriverId, [], Monday);

        Assert.Multiple(() =>
        {
            Assert.That(status.CanDrive, Is.True);
            Assert.That(status.MinutesUntilBreak, Is.EqualTo(270));
            Assert.That(status.MinutesUntilDailyLimit, Is.EqualTo(600));
        });
    }

    [Test]
    public void Degerlendirme_aninda_biten_surus_kirpilir()
    {
        // Devam eden kayıt gelecekteki bitişle gelirse yalnızca şu ana kadarı sayılır.
        var segments = new List<DutySegment>
        {
            new(DutyActivity.Driving, Monday, Monday.AddHours(10)),
        };

        var status = DrivingHours.Evaluate(DriverId, segments, Monday.AddHours(3));

        Assert.That(status.ShiftDrivingMinutes, Is.EqualTo(180));
    }

    [Test]
    public void Kalan_sure_en_dar_sinirdan_hesaplanir()
    {
        // Günlük sınıra 30 dakika kalmışsa, mola sınırına daha çok kalsa bile 30'dur.
        var status = Evaluate(new Timeline(Monday)
            .Drive(270).Rest(45).Drive(270).Rest(45).Drive(30));

        Assert.Multiple(() =>
        {
            Assert.That(status.MinutesUntilDailyLimit, Is.EqualTo(30));
            Assert.That(status.AvailableUntil, Is.EqualTo(status.CanDrive
                ? new DateTime(2026, 6, 8, 6, 0, 0, DateTimeKind.Utc).AddMinutes(660 + 30)
                : null));
        });
    }

    [Test]
    public void Sure_bicimi_okunabilir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DrivingHours.Format(450), Is.EqualTo("7s 30dk"));
            Assert.That(DrivingHours.Format(45), Is.EqualTo("45dk"));
        });
    }
}
