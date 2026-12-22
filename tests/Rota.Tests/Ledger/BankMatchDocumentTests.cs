using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Tests.Ledger;

/// <summary>
/// Banka eşleşmesinin belgeye işlenmesi.
///
/// <para><b>Bulunan hata:</b> banka hareketi bir faturayla eşleştirildiğinde yalnızca
/// yevmiye yazılıyor ve hareket işaretleniyordu; faturaya hiç dokunulmuyordu. Para tahsil
/// edilmiş, defterde 120 alacaklanmış ama fatura açık kalıyordu. İki sonucu vardı: müşteri
/// cari hesabında hâlâ borçlu görünüyordu (yardımcı defter büyük defterle ayrışıyor) ve
/// aynı fatura başka bir hareketle <b>yeniden</b> eşleştirilebiliyordu — aday süzgeci
/// <c>Balance &gt; 0</c> olduğu için.</para>
///
/// <para>Bu testler belgenin ödeme durumunu ve geri almayı sabitliyor; eşleşmenin
/// muhasebe kaydı ayrı yazıldığı için burada yevmiye üretilmiyor.</para>
/// </summary>
[TestFixture]
public sealed class BankMatchDocumentTests
{
    private static readonly DateTime Now = new(2026, 8, 15, 10, 0, 0, DateTimeKind.Utc);

    private static LedgerInvoice SentInvoice(long total)
    {
        var invoice = LedgerInvoice.Create(
            "FTR-1", DateOnly.FromDateTime(Now), customerId: Guid.CreateVersion7());

        invoice.Recalculate([LedgerInvoiceItem.Create(invoice.Id, "Taşıma", total, taxRate: 0m)]);
        return invoice;
    }

    [Test]
    public void Eslesme_faturayi_kapatiyor()
    {
        var invoice = SentInvoice(1_000_00);

        Assert.That(invoice.RecordPayment(1_000_00, Now), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(invoice.Balance, Is.Zero, "kapanan fatura yeniden eşleştirilemez");
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Paid));
            Assert.That(invoice.AmountPaid, Is.EqualTo(1_000_00));
        });
    }

    [Test]
    public void Kismi_tahsilat_faturayi_acik_birakiyor()
    {
        var invoice = SentInvoice(1_000_00);

        invoice.RecordPayment(400_00, Now);

        Assert.Multiple(() =>
        {
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Partial));
            Assert.That(invoice.Balance, Is.EqualTo(600_00), "kalan için eşleşme sürebilmeli");
        });
    }

    [Test]
    public void Eslesme_bozulunca_tahsilat_geri_aliniyor()
    {
        // Geri alma yolu olmadan eşleşme bozulunca fatura ödenmiş kalıyordu: para bankadan
        // geri çıkmış olmasına rağmen bir daha tahsilat beklenmezdi.
        var invoice = SentInvoice(1_000_00);
        invoice.RecordPayment(1_000_00, Now);

        Assert.That(invoice.ReversePayment(1_000_00), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(invoice.AmountPaid, Is.Zero);
            Assert.That(invoice.Balance, Is.EqualTo(1_000_00));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Sent), "yeniden tahsil edilebilir");
            Assert.That(invoice.PaidAt, Is.Null);
        });
    }

    [Test]
    public void Kismi_geri_alma_kalani_koruyor()
    {
        var invoice = SentInvoice(1_000_00);
        invoice.RecordPayment(400_00, Now);
        invoice.RecordPayment(600_00, Now);

        invoice.ReversePayment(600_00);

        Assert.Multiple(() =>
        {
            Assert.That(invoice.AmountPaid, Is.EqualTo(400_00));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Partial));
            Assert.That(invoice.Balance, Is.EqualTo(600_00));
        });
    }

    [Test]
    public void Islenmemis_tutar_geri_alinamaz()
    {
        var invoice = SentInvoice(1_000_00);
        invoice.RecordPayment(300_00, Now);

        Assert.That(invoice.ReversePayment(500_00), Is.False,
            "olmayan tahsilatı geri almak bakiyeyi şişirirdi");
        Assert.That(invoice.AmountPaid, Is.EqualTo(300_00));
    }

    [Test]
    public void Fazla_tahsilat_reddediliyor()
    {
        // Aynı faturaya ikinci kez eşleşme denenirse burada durur.
        var invoice = SentInvoice(1_000_00);
        invoice.RecordPayment(1_000_00, Now);

        Assert.That(invoice.RecordPayment(1_000_00, Now), Is.False);
        Assert.That(invoice.AmountPaid, Is.EqualTo(1_000_00));
    }

    // ── Hakediş ─────────────────────────────────────────────────────────────

    private static CarrierSettlement ApprovedSettlement(long total)
    {
        var settlement = CarrierSettlement.Create(
            CarrierSettlement.BuildNumber(2026, 1), Guid.CreateVersion7(),
            new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31), DateOnly.FromDateTime(Now));

        settlement.Recalculate(subtotal: total, deductionTotal: 0);
        settlement.Approve(Now);

        return settlement;
    }

    [Test]
    public void Hakedis_odemesi_geri_alinabiliyor()
    {
        var settlement = ApprovedSettlement(2_000_00);
        settlement.RecordPayment(2_000_00, Now);

        Assert.That(settlement.Status, Is.EqualTo(SettlementStatus.Paid));

        Assert.That(settlement.ReversePayment(2_000_00), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(settlement.AmountPaid, Is.Zero);
            Assert.That(settlement.Status, Is.EqualTo(SettlementStatus.Approved),
                "yeniden ödenebilir olmalı");
            Assert.That(settlement.PaidAt, Is.Null);
        });
    }

    [Test]
    public void Hakediste_kismi_geri_alma_durumu_kismiye_dusuruyor()
    {
        var settlement = ApprovedSettlement(2_000_00);
        settlement.RecordPayment(2_000_00, Now);

        settlement.ReversePayment(500_00);

        Assert.Multiple(() =>
        {
            Assert.That(settlement.AmountPaid, Is.EqualTo(1_500_00));
            Assert.That(settlement.Status, Is.EqualTo(SettlementStatus.PartiallyPaid));
        });
    }
}
