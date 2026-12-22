using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Form Ba/Bs derlemesi. Haddin nasıl uygulandığı bildirimi doğrudan etkiler: belge
/// bazında süzmek eksik beyan üretir.
/// </summary>
[TestFixture]
public sealed class BaBsFormTests
{
    private static BaBsDocument Doc(
        string? taxNumber, string party, long net, int day = 10, bool electronic = false,
        int month = 5) =>
        new(taxNumber, party, $"FTR-{day}", new DateOnly(2026, month, day), net, electronic);

    private static BaBsSection Build(
        IReadOnlyList<BaBsDocument> documents, long threshold = BaBsForm.DefaultThreshold,
        bool excludeElectronic = true) =>
        BaBsForm.Build(BaBsKind.Sales, 2026, 5, documents, threshold, excludeElectronic);

    [Test]
    public void Had_belge_bazinda_degil_cari_toplaminda_uygulanir()
    {
        // İki fatura ayrı ayrı haddin altında ama toplamı geçiyor: bildirime girmeli.
        var section = Build([
            Doc("1234567890", "Anadolu Nakliyat", 3_000_00, 5),
            Doc("1234567890", "Anadolu Nakliyat", 3_000_00, 18),
        ]);

        Assert.That(section.Lines, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(section.Lines[0].TotalAmount, Is.EqualTo(6_000_00));
            Assert.That(section.Lines[0].DocumentCount, Is.EqualTo(2));
        });
    }

    [Test]
    public void Haddin_altinda_kalan_cari_bildirime_girmez_ama_sayilir()
    {
        var section = Build([Doc("1234567890", "Küçük Cari", 2_000_00)]);

        Assert.Multiple(() =>
        {
            Assert.That(section.Lines, Is.Empty);
            Assert.That(section.BelowThreshold, Is.EqualTo(1));
        });
    }

    [Test]
    public void Hadde_esit_tutar_bildirime_girer()
    {
        var section = Build([Doc("1234567890", "Sınır Cari", 5_000_00)]);

        Assert.That(section.Lines, Has.Count.EqualTo(1));
    }

    [Test]
    public void E_belge_bildirimden_cikarilir()
    {
        // 1.7.2021'den itibaren e-Fatura/e-Arşiv Ba/Bs'ye dahil edilmez.
        var section = Build([
            Doc("1234567890", "Anadolu", 10_000_00, 5, electronic: true),
            Doc("1234567890", "Anadolu", 8_000_00, 12),
        ]);

        Assert.Multiple(() =>
        {
            Assert.That(section.Excluded, Is.EqualTo(1));
            Assert.That(section.Lines[0].TotalAmount, Is.EqualTo(8_000_00));
        });
    }

    [Test]
    public void Istisna_kapatilirsa_e_belge_de_bildirime_girer()
    {
        // Kural değişebilir; istisna dışarıdan verilir.
        var section = Build([
            Doc("1234567890", "Anadolu", 10_000_00, 5, electronic: true),
        ], excludeElectronic: false);

        Assert.That(section.Lines, Has.Count.EqualTo(1));
        Assert.That(section.Excluded, Is.Zero);
    }

    [Test]
    public void Vergi_numarasi_olmayan_cari_bildirilemez_ve_raporlanir()
    {
        // Sessizce düşürmek eksik beyan demektir; kullanıcı eksiği görmeli.
        var section = Build([
            Doc(null, "Vergi Nosuz Cari", 20_000_00),
            Doc("1234567890", "Anadolu", 20_000_00),
        ]);

        Assert.Multiple(() =>
        {
            Assert.That(section.Lines, Has.Count.EqualTo(1));
            Assert.That(section.MissingTaxNumber, Has.Count.EqualTo(1));
            Assert.That(section.MissingTaxNumber[0], Is.EqualTo("Vergi Nosuz Cari"));
        });
    }

    [Test]
    public void Baska_donemin_belgesi_alinmaz()
    {
        var section = Build([
            Doc("1234567890", "Anadolu", 20_000_00, 10, month: 4),
            Doc("1234567890", "Anadolu", 8_000_00, 10, month: 5),
        ]);

        Assert.That(section.Lines[0].TotalAmount, Is.EqualTo(8_000_00));
    }

    [Test]
    public void Ayni_vergi_numarasi_farkli_yazimda_tek_satirda_toplanir()
    {
        // Cari adı belgeden belgeye değişebilir; kimlik vergi numarasıdır.
        var section = Build([
            Doc("1234567890", "ANADOLU NAKLIYAT A.Ş.", 4_000_00, 5),
            Doc("1234567890", "Anadolu Nakliyat AŞ", 4_000_00, 6),
            Doc("1234567890", "Anadolu Nakliyat AŞ", 4_000_00, 7),
        ]);

        Assert.That(section.Lines, Has.Count.EqualTo(1));
        Assert.That(section.Lines[0].PartyName, Is.EqualTo("Anadolu Nakliyat AŞ"),
            "en sık geçen yazım kullanılır");
    }

    [Test]
    public void Satirlar_tutara_gore_buyukten_kucuge_siralanir()
    {
        var section = Build([
            Doc("1111111111", "Küçük", 6_000_00),
            Doc("2222222222", "Büyük", 90_000_00),
        ]);

        Assert.That(section.Lines[0].PartyName, Is.EqualTo("Büyük"));
    }

    [Test]
    public void Bildirim_toplami_satirlarin_toplamidir()
    {
        var section = Build([
            Doc("1111111111", "A", 6_000_00),
            Doc("2222222222", "B", 9_000_00),
            Doc("3333333333", "C", 1_000_00),
        ]);

        Assert.Multiple(() =>
        {
            Assert.That(section.Total, Is.EqualTo(15_000_00), "haddin altındaki C girmez");
            Assert.That(section.DocumentCount, Is.EqualTo(2));
        });
    }

    [Test]
    public void Son_verilme_gunu_takip_eden_ayin_son_gunudur()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BaBsForm.DueDate(2026, 5), Is.EqualTo(new DateOnly(2026, 6, 30)));
            Assert.That(BaBsForm.DueDate(2026, 12), Is.EqualTo(new DateOnly(2027, 1, 31)),
                "yıl devri");
            Assert.That(BaBsForm.DueDate(2028, 1), Is.EqualTo(new DateOnly(2028, 2, 29)),
                "artık yıl");
        });
    }

    [Test]
    public void Vergi_numarasi_bicimi_sadelestirilir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Contact.NormalizeTaxNumber("123 456 7890"), Is.EqualTo("1234567890"));
            Assert.That(Contact.NormalizeTaxNumber("123-4567-890"), Is.EqualTo("1234567890"));
            Assert.That(Contact.NormalizeTaxNumber("12345678901"), Is.EqualTo("12345678901"), "TCKN");
            Assert.That(Contact.NormalizeTaxNumber("12345"), Is.Null, "eksik haneli kabul edilmez");
            Assert.That(Contact.NormalizeTaxNumber(""), Is.Null);
        });
    }
}

/// <summary>Mutabakat talebinin durum makinesi ve jeton kuralları.</summary>
[TestFixture]
public sealed class ReconciliationRequestTests
{
    private static readonly DateTime Now = new(2026, 6, 5, 9, 0, 0, DateTimeKind.Utc);

    private static ReconciliationRequest Request(long ourAmount = 50_000_00, int validDays = 30) =>
        ReconciliationRequest.Create("MTB-2026-0001", ReconciliationKind.CurrentAccount,
            Guid.NewGuid(), "contact", "Anadolu Nakliyat", 2026, 5, ourAmount, Now,
            validDays: validDays);

    [Test]
    public void Yeni_talep_taslak_baslar_ve_jetonu_vardir()
    {
        var request = Request();

        Assert.Multiple(() =>
        {
            Assert.That(request.Status, Is.EqualTo(ReconciliationStatus.Draft));
            Assert.That(request.Token, Has.Length.EqualTo(64));
            Assert.That(request.ExpiresAt, Is.EqualTo(Now.AddDays(30)));
        });
    }

    [Test]
    public void Jetonlar_birbirinden_farklidir()
    {
        // Tahmin edilebilir jeton başkasının cari bakiyesini açığa çıkarırdı.
        var tokens = Enumerable.Range(0, 20).Select(_ => Request().Token).ToHashSet();

        Assert.That(tokens, Has.Count.EqualTo(20));
    }

    [Test]
    public void Gonderilmemis_talep_yanitlanamaz()
    {
        var request = Request();

        Assert.That(request.Respond(50_000_00, Now), Is.False);
    }

    [Test]
    public void Ayni_tutar_bildirilirse_mutabik_sayilir()
    {
        var request = Request(50_000_00);
        request.Send(Now);

        Assert.That(request.Respond(50_000_00, Now.AddDays(2)), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(request.Status, Is.EqualTo(ReconciliationStatus.Agreed));
            Assert.That(request.Difference, Is.Zero);
        });
    }

    [Test]
    public void Farkli_tutar_bildirilirse_ihtilafli_olur()
    {
        // "Onayladım ama tutarım farklı" diye bir durum yoktur.
        var request = Request(50_000_00);
        request.Send(Now);
        request.Respond(48_500_00, Now.AddDays(2), "İki fatura kaydımızda yok");

        Assert.Multiple(() =>
        {
            Assert.That(request.Status, Is.EqualTo(ReconciliationStatus.Disputed));
            Assert.That(request.Difference, Is.EqualTo(1_500_00));
            Assert.That(request.ResponseNote, Does.Contain("kaydımızda yok"));
        });
    }

    [Test]
    public void Suresi_dolan_baglanti_yanit_kabul_etmez()
    {
        var request = Request(validDays: 7);
        request.Send(Now);

        Assert.That(request.Respond(50_000_00, Now.AddDays(8)), Is.False);
        Assert.That(request.Status, Is.EqualTo(ReconciliationStatus.Sent), "durum değişmemeli");
    }

    [Test]
    public void Suresi_dolan_talep_isaretlenir_ve_yeniden_gonderilebilir()
    {
        var request = Request(validDays: 7);
        request.Send(Now);

        Assert.That(request.Expire(Now.AddDays(8)), Is.True);
        Assert.That(request.Status, Is.EqualTo(ReconciliationStatus.Expired));
        Assert.That(request.Send(Now.AddDays(9)), Is.True);
    }

    [Test]
    public void Suresi_dolmamis_talep_kapatilmaz()
    {
        var request = Request();
        request.Send(Now);

        Assert.That(request.Expire(Now.AddDays(2)), Is.False);
    }

    [Test]
    public void Yenileme_eski_baglantiyi_gecersiz_kilar()
    {
        var request = Request();
        var oldToken = request.Token;

        request.Renew(Now.AddDays(40));

        Assert.Multiple(() =>
        {
            Assert.That(request.Token, Is.Not.EqualTo(oldToken));
            Assert.That(request.ExpiresAt, Is.EqualTo(Now.AddDays(70)));
        });
    }

    [Test]
    public void Yanitlanan_talep_ikinci_kez_yanitlanamaz()
    {
        var request = Request();
        request.Send(Now);
        request.Respond(50_000_00, Now.AddDays(1));

        Assert.That(request.Respond(10_000_00, Now.AddDays(2)), Is.False);
    }

    [Test]
    public void Gecersiz_ay_reddedilir()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ReconciliationRequest.Create("MTB-1", ReconciliationKind.BaBs, Guid.NewGuid(),
                "contact", "Anadolu", 2026, 13, 0, Now));
    }
}
