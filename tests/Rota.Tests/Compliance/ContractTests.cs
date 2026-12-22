using Rota.Domain.Entities;

namespace Rota.Tests.Compliance;

/// <summary>
/// Sözleşme yaşam döngüsü. Süresi dolmuş sözleşmenin fiyatıyla taşımaya devam etmek
/// en sık rastlanan gelir kaybıdır; yürürlük tarihleri bu yüzden ayrı ayrı test edilir.
/// </summary>
[TestFixture]
public sealed class ContractTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private static Contract Create(
        DateOnly? startsOn = null, DateOnly? endsOn = null, bool autoRenews = false,
        int renewalMonths = 12) =>
        Contract.Create("SZL-2026-0001", "Yıllık taşıma sözleşmesi", ContractKind.Customer,
            Guid.NewGuid(), "Anadolu Nakliyat", startsOn ?? Today.AddMonths(-6),
            endsOn ?? Today.AddMonths(6), autoRenews, renewalMonths);

    [Test]
    public void Yeni_sozlesme_taslak_baslar_ve_yurulukte_degildir()
    {
        var contract = Create();

        Assert.Multiple(() =>
        {
            Assert.That(contract.Status, Is.EqualTo(ContractStatus.Draft));
            Assert.That(contract.IsEffectiveOn(Today), Is.False, "imzalanmamış sözleşme bağlamaz");
        });
    }

    [Test]
    public void Imzalanan_sozlesme_yurulugu_girer()
    {
        var contract = Create();
        contract.Activate(Now);

        Assert.Multiple(() =>
        {
            Assert.That(contract.IsEffectiveOn(Today), Is.True);
            Assert.That(contract.SignedAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public void Baslangictan_once_ve_bitisten_sonra_gecerli_degildir()
    {
        var contract = Create(Today.AddDays(10), Today.AddDays(40));
        contract.Activate(Now);

        Assert.Multiple(() =>
        {
            Assert.That(contract.IsEffectiveOn(Today.AddDays(9)), Is.False);
            Assert.That(contract.IsEffectiveOn(Today.AddDays(10)), Is.True, "başlangıç dahil");
            Assert.That(contract.IsEffectiveOn(Today.AddDays(40)), Is.True, "bitiş dahil");
            Assert.That(contract.IsEffectiveOn(Today.AddDays(41)), Is.False);
        });
    }

    [Test]
    public void Belirsiz_sureli_sozlesme_bitmez()
    {
        var contract = Contract.Create("SZL-1", "Süresiz", ContractKind.Carrier,
            Guid.NewGuid(), "Beta Taşımacılık", Today.AddYears(-3));

        contract.Activate(Now);

        Assert.Multiple(() =>
        {
            Assert.That(contract.IsEffectiveOn(Today.AddYears(5)), Is.True);
            Assert.That(contract.DaysToExpiry(Today), Is.Null);
        });
    }

    [Test]
    public void Belirsiz_sureli_sozlesme_kendiliginden_uzayamaz()
    {
        // Uzayacak bir bitiş tarihi yok; kurulum baştan reddedilmeli.
        Assert.Throws<ArgumentException>(() =>
            Contract.Create("SZL-1", "Süresiz", ContractKind.Customer, Guid.NewGuid(),
                "Anadolu", Today, autoRenews: true));
    }

    [Test]
    public void Bitis_baslangictan_once_olamaz()
    {
        Assert.Throws<ArgumentException>(() =>
            Contract.Create("SZL-1", "Hatalı", ContractKind.Customer, Guid.NewGuid(),
                "Anadolu", Today, Today.AddDays(-1)));
    }

    [Test]
    public void Suresi_gecen_sozlesme_kapanir()
    {
        var contract = Create(Today.AddMonths(-13), Today.AddDays(-1));
        contract.Activate(Now);

        Assert.That(contract.Expire(Today), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(contract.Status, Is.EqualTo(ContractStatus.Expired));
            Assert.That(contract.IsEffectiveOn(Today), Is.False);
        });
    }

    [Test]
    public void Suresi_gecmeyen_sozlesme_kapanmaz()
    {
        var contract = Create();
        contract.Activate(Now);

        Assert.That(contract.Expire(Today), Is.False);
    }

    [Test]
    public void Kendiliginden_uzama_bitisi_ileri_alir()
    {
        var contract = Create(endsOn: Today.AddDays(-1), autoRenews: true, renewalMonths: 12);
        contract.Activate(Now);

        Assert.That(contract.Renew(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(contract.EndsOn, Is.EqualTo(Today.AddDays(-1).AddMonths(12)));
            Assert.That(contract.Status, Is.EqualTo(ContractStatus.Active));
        });
    }

    [Test]
    public void Uzama_sarti_yoksa_uzamaz()
    {
        var contract = Create();
        contract.Activate(Now);

        Assert.That(contract.Renew(), Is.False);
    }

    [Test]
    public void Feshedilen_sozlesme_uzamaz()
    {
        var contract = Create(autoRenews: true);
        contract.Activate(Now);
        contract.Terminate("Hizmet kalitesi", Now);

        Assert.Multiple(() =>
        {
            Assert.That(contract.Renew(), Is.False);
            Assert.That(contract.IsEffectiveOn(Today), Is.False);
            Assert.That(contract.TerminationReason, Does.Contain("kalite"));
        });
    }

    [Test]
    public void Ayni_sozlesme_iki_kez_feshedilemez()
    {
        var contract = Create();
        contract.Activate(Now);
        contract.Terminate("Gerekçe", Now);

        Assert.That(contract.Terminate("İkinci", Now), Is.False);
    }

    [Test]
    public void Gerekcesiz_fesih_varsayilan_metin_yazar()
    {
        var contract = Create();
        contract.Activate(Now);
        contract.Terminate("  ", Now);

        Assert.That(contract.TerminationReason, Is.EqualTo("Gerekçe belirtilmedi."));
    }

    [Test]
    public void Fesih_bildirim_son_gunu_bitisten_geriye_sayilir()
    {
        // Asıl kaçırılan tarih budur: bildirim süresi geçince sözleşme bir dönem daha bağlar.
        var contract = Create(endsOn: Today.AddDays(45), autoRenews: true);

        Assert.That(contract.NoticeDeadline(30), Is.EqualTo(Today.AddDays(15)));
    }

    [Test]
    public void Uzamayan_sozlesmede_bildirim_son_gunu_yoktur()
    {
        Assert.That(Create().NoticeDeadline(30), Is.Null);
    }

    [Test]
    public void Bitise_kalan_gun_hesaplanir()
    {
        var contract = Create(endsOn: Today.AddDays(20));

        Assert.Multiple(() =>
        {
            Assert.That(contract.DaysToExpiry(Today), Is.EqualTo(20));
            Assert.That(contract.DaysToExpiry(Today.AddDays(25)), Is.EqualTo(-5));
        });
    }

    // ── Şartlar ─────────────────────────────────────────────────────────────────

    [Test]
    public void Sart_degeri_negatif_olamaz()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ContractTerm.Create(Guid.NewGuid(), ContractTermType.FreeWaitingMinutes, -1));
    }

    [Test]
    public void Parasal_sartlar_ayirt_edilir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Contract.IsMonetary(ContractTermType.DemurrageHourlyRate), Is.True);
            Assert.That(Contract.IsMonetary(ContractTermType.LiabilityCap), Is.True);
            Assert.That(Contract.IsMonetary(ContractTermType.FreeWaitingMinutes), Is.False);
            Assert.That(Contract.IsMonetary(ContractTermType.PaymentTermDays), Is.False);
        });
    }
}
