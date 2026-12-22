using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Ledger;
using Rota.Infrastructure.EInvoice;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// KDV tevkifatı hesabı. Tevkifatı toplamdan düşmeyen bir sistem müşteriden fazla para
/// ister ve alacak bakiyesi hiç kapanmaz; 391'e hesaplanan KDV'nin tamamını yazan sistem
/// de hiç doğmayacak bir KDV borcu yaratır. İkisi de sessiz hatadır.
/// </summary>
[TestFixture]
public sealed class VatWithholdingCalculationTests
{
    [Test]
    public void Iki_onda_bir_tevkifat_kdvyi_boler()
    {
        // 100.000 TL matrah, %20 KDV = 20.000; 2/10 tevkifat → 4.000 alıcıda, 16.000 satıcıda.
        var result = VatWithholding.Calculate(20_000_00, 2, 10);

        Assert.Multiple(() =>
        {
            Assert.That(result.WithheldVat, Is.EqualTo(4_000_00));
            Assert.That(result.CollectedVat, Is.EqualTo(16_000_00));
            Assert.That(result.CalculatedVat, Is.EqualTo(20_000_00));
        });
    }

    [Test]
    public void Tevkif_edilen_ve_tahsil_edilen_toplami_hesaplanan_kdvye_esit()
    {
        // Kuruş artığı bir tarafa gitmeli; ikisinin toplamı asla hesaplanan KDV'yi aşmamalı.
        foreach (var vat in new long[] { 1, 7, 33, 101, 999, 1_234_57, 8_765_43 })
        {
            foreach (var (n, d) in new[] { (2, 10), (5, 10), (7, 10), (9, 10), (1, 3) })
            {
                var result = VatWithholding.Calculate(vat, n, d);

                Assert.That(result.WithheldVat + result.CollectedVat, Is.EqualTo(vat),
                    $"{vat} kuruş, {n}/{d} oranında bölündüğünde toplam korunmalı");
            }
        }
    }

    [Test]
    public void Sifir_oran_tevkifatsiz_sayilir()
    {
        var result = VatWithholding.Calculate(20_000_00, 0, 0);

        Assert.Multiple(() =>
        {
            Assert.That(result.WithheldVat, Is.Zero);
            Assert.That(result.CollectedVat, Is.EqualTo(20_000_00));
            Assert.That(result.HasWithholding, Is.False);
        });
    }

    [Test]
    public void Kdv_yoksa_tevkifat_da_yok()
    {
        Assert.That(VatWithholding.Calculate(0, 2, 10).WithheldVat, Is.Zero);
    }

    [Test]
    public void Tamami_tevkif_edilen_oran_reddedilir()
    {
        Assert.Throws<ArgumentException>(() => VatWithholding.Calculate(1_000_00, 10, 10));
    }

    [TestCase(2, 10, true)]
    [TestCase(0, 0, true, Description = "Tevkifatsız")]
    [TestCase(10, 10, false)]
    [TestCase(-1, 10, false)]
    [TestCase(2, 0, false)]
    public void Oran_dogrulamasi(int numerator, int denominator, bool beklenen)
    {
        Assert.That(VatWithholding.IsValidRate(numerator, denominator), Is.EqualTo(beklenen));
    }

    [Test]
    public void On_tanimlar_gecerli_oranlar_tasir()
    {
        Assert.That(
            VatWithholding.Presets.All(p => VatWithholding.IsValidRate(p.Numerator, p.Denominator)),
            Is.True);
    }
}

/// <summary>Tevkifatın fatura toplamına ve deftere etkisi.</summary>
[TestFixture]
public sealed class InvoiceWithholdingTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 10, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => InvoiceWithholdingTests.Now;
    }

    private static LedgerInvoiceItem Line(long unitPrice, decimal taxRate = 20m, decimal qty = 1) =>
        LedgerInvoiceItem.Create(Guid.CreateVersion7(), "Taşıma hizmeti", unitPrice, qty, taxRate, 0, null, 1);

    private static LedgerInvoice Invoice() =>
        LedgerInvoice.Create("RTA2026000000001", new DateOnly(2026, 5, 20));

    [Test]
    public void Tevkifatsiz_fatura_toplami_degismez()
    {
        var invoice = Invoice();
        var items = new[] { Line(100_000_00) };
        invoice.Recalculate(items);

        Assert.Multiple(() =>
        {
            Assert.That(invoice.Subtotal, Is.EqualTo(100_000_00));
            Assert.That(invoice.TaxTotal, Is.EqualTo(20_000_00));
            Assert.That(invoice.Total, Is.EqualTo(120_000_00));
            Assert.That(invoice.WithheldVat, Is.Zero);
        });
    }

    [Test]
    public void Tevkifat_toplamdan_dusulur_kdv_gosterilmeye_devam_eder()
    {
        var invoice = Invoice();
        var items = new[] { Line(100_000_00) };
        invoice.SetWithholding("617", 2, 10, items);

        Assert.Multiple(() =>
        {
            Assert.That(invoice.TaxTotal, Is.EqualTo(20_000_00), "hesaplanan KDV faturada görünür");
            Assert.That(invoice.WithheldVat, Is.EqualTo(4_000_00));
            Assert.That(invoice.CollectedVat, Is.EqualTo(16_000_00));
            Assert.That(invoice.Total, Is.EqualTo(116_000_00), "tahsil edilecek tutar");
            Assert.That(invoice.Balance, Is.EqualTo(116_000_00));
        });
    }

    [Test]
    public void Kalem_eklendiginde_tevkifat_yeniden_hesaplanir()
    {
        var invoice = Invoice();
        invoice.SetWithholding("617", 2, 10, [Line(100_000_00)]);

        invoice.Recalculate([Line(100_000_00), Line(50_000_00)]);

        Assert.Multiple(() =>
        {
            Assert.That(invoice.TaxTotal, Is.EqualTo(30_000_00));
            Assert.That(invoice.WithheldVat, Is.EqualTo(6_000_00));
            Assert.That(invoice.Total, Is.EqualTo(174_000_00));
        });
    }

    [Test]
    public void Gecersiz_oran_reddedilir()
    {
        var invoice = Invoice();

        Assert.Throws<ArgumentException>(() => invoice.SetWithholding("617", 12, 10, [Line(1_000_00)]));
    }

    [Test]
    public void Tahsilat_tevkifatli_toplami_kapatir()
    {
        var invoice = Invoice();
        invoice.SetWithholding("617", 2, 10, [Line(100_000_00)]);

        var accepted = invoice.RecordPayment(116_000_00, Now);

        Assert.Multiple(() =>
        {
            Assert.That(accepted, Is.True, "tevkifatlı fatura tahsil edildiğinde kapanmalı");
            Assert.That(invoice.Balance, Is.Zero);
            Assert.That(invoice.Status, Is.EqualTo(Rota.Domain.Enums.InvoiceStatus.Paid));
        });
    }

    [Test]
    public void Tevkifat_dusulmeseydi_bakiye_kapanmazdi()
    {
        // Hatanın somut hâli: 120.000 beklenirken müşteri 116.000 öder, 4.000 sonsuza kadar
        // açık alacak olarak kalır ve yaşlandırma raporunu kirletir.
        var invoice = Invoice();
        invoice.Recalculate([Line(100_000_00)]);

        Assert.That(invoice.RecordPayment(116_000_00, Now), Is.True);
        Assert.That(invoice.Balance, Is.EqualTo(4_000_00));
    }

    // ── Defter etkisi ────────────────────────────────────────────────────────

    private static async Task<(TestApplicationDbContext Db, InvoiceService Invoices)> BuildAsync()
    {
        var db = TestApplicationDbContext.CreateInMemory();
        var clock = new FixedClock();

        var rates = new ExchangeRateService(
            db, new HttpClient(), clock, NullLogger<ExchangeRateService>.Instance);

        var ledger = new LedgerService(db, clock, rates, new TestNumberSequences(db));
        await ledger.ProvisionDefaultAccountsAsync();

        var differences = new ExchangeDifferenceService(db, ledger, rates, clock);
        var invoices = new InvoiceService(
            db, ledger, rates, differences, new TestNumberSequences(db),
            Options.Create(new EInvoiceSettings()), clock);

        return (db, invoices);
    }

    [Test]
    public async Task Tevkif_edilen_kdv_391_e_yazilmaz()
    {
        var (db, invoices) = await BuildAsync();
        using var _ = db;

        var invoice = await invoices.CreateAsync(
            [new InvoiceLineInput("Taşıma hizmeti", 100_000_00)],
            withholding: new VatWithholdingInput("617", 2, 10));

        await invoices.RecogniseRevenueAsync(invoice.Id);

        var vat = await db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.CalculatedVat);
        var receivable = await db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.AccountsReceivable);
        var sales = await db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.DomesticSales);

        Assert.Multiple(() =>
        {
            Assert.That(vat.Balance, Is.EqualTo(16_000_00), "391 yalnızca tahsil edilecek KDV'yi taşır");
            Assert.That(receivable.Balance, Is.EqualTo(116_000_00), "120 fatura toplamı kadar borçlanır");
            Assert.That(sales.Balance, Is.EqualTo(100_000_00), "matrah değişmez");
        });
    }

    [Test]
    public async Task Tevkifatli_faturada_mizan_dengede_kalir()
    {
        var (db, invoices) = await BuildAsync();
        using var _ = db;

        var invoice = await invoices.CreateAsync(
            [new InvoiceLineInput("Taşıma hizmeti", 37_450_00)],
            withholding: new VatWithholdingInput("617", 2, 10));

        await invoices.RecogniseRevenueAsync(invoice.Id);

        var debits = await db.LedgerJournals.SumAsync(j => j.BaseAmount);
        var accounts = await db.LedgerAccounts.ToListAsync();
        long net = 0;

        foreach (var account in accounts)
        {
            var d = await db.LedgerJournals.Where(j => j.DebitAccountId == account.Id)
                .SumAsync(j => (long?)j.BaseAmount) ?? 0;
            var c = await db.LedgerJournals.Where(j => j.CreditAccountId == account.Id)
                .SumAsync(j => (long?)j.BaseAmount) ?? 0;
            net += d - c;
        }

        Assert.Multiple(() =>
        {
            Assert.That(net, Is.Zero);
            Assert.That(debits, Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task Carinin_varsayilan_tevkifati_faturaya_uygulanir()
    {
        // Belirlenmiş alıcı olmak carinin özelliği; her fatura kesiminde hatırlanması
        // beklenirse tevkifat er geç atlanır.
        var (db, invoices) = await BuildAsync();
        using var _ = db;

        var contact = Contact.Create("Belirlenmiş Alıcı A.Ş.");
        contact.SetWithholding("617", 2, 10);
        db.Contacts.Add(contact);
        await db.SaveChangesAsync();

        var invoice = await invoices.CreateAsync(
            [new InvoiceLineInput("Taşıma hizmeti", 100_000_00)],
            customerId: contact.Id, customerType: "contact");

        Assert.Multiple(() =>
        {
            Assert.That(invoice.WithholdingCode, Is.EqualTo("617"));
            Assert.That(invoice.WithheldVat, Is.EqualTo(4_000_00));
            Assert.That(invoice.Total, Is.EqualTo(116_000_00));
        });
    }

    [Test]
    public async Task Faturaya_verilen_tevkifat_cari_varsayilanini_ezer()
    {
        var (db, invoices) = await BuildAsync();
        using var _ = db;

        var contact = Contact.Create("Belirlenmiş Alıcı A.Ş.");
        contact.SetWithholding("617", 2, 10);
        db.Contacts.Add(contact);
        await db.SaveChangesAsync();

        var invoice = await invoices.CreateAsync(
            [new InvoiceLineInput("Taşıma hizmeti", 100_000_00)],
            customerId: contact.Id, customerType: "contact",
            withholding: VatWithholdingInput.None);

        Assert.That(invoice.WithheldVat, Is.Zero);
    }

    [Test]
    public async Task Deftere_islenmis_faturanin_tevkifati_degistirilemez()
    {
        // Tevkifat KDV beyanını doğrudan etkiler; sonradan değişmesi verilmiş beyanla
        // defteri çelişkiye düşürür.
        var (db, invoices) = await BuildAsync();
        using var _ = db;

        var invoice = await invoices.CreateAsync([new InvoiceLineInput("Taşıma hizmeti", 100_000_00)]);
        await invoices.RecogniseRevenueAsync(invoice.Id);

        var changed = await invoices.SetWithholdingAsync(
            invoice.Id, new VatWithholdingInput("617", 2, 10));

        Assert.Multiple(() =>
        {
            Assert.That(changed, Is.False);
            Assert.That(invoice.WithheldVat, Is.Zero);
        });
    }

    [Test]
    public async Task Taslak_faturanin_tevkifati_sonradan_belirlenebilir()
    {
        var (db, invoices) = await BuildAsync();
        using var _ = db;

        var invoice = await invoices.CreateAsync([new InvoiceLineInput("Taşıma hizmeti", 100_000_00)]);

        var changed = await invoices.SetWithholdingAsync(
            invoice.Id, new VatWithholdingInput("617", 2, 10));

        Assert.Multiple(() =>
        {
            Assert.That(changed, Is.True);
            Assert.That(invoice.WithheldVat, Is.EqualTo(4_000_00));
            Assert.That(invoice.Total, Is.EqualTo(116_000_00));
        });
    }
}
