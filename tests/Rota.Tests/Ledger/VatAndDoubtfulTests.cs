using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Infrastructure.EInvoice;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Ay sonu KDV mahsuplaştırması.
///
/// <para>391 ve 191 ay boyunca birbirinden bağımsız birikiyordu; mahsup hiç
/// yapılmıyordu. Sonuç: iki hesap da şişik kalıyor, ödenecek KDV 360'a hiç düşmüyor ve
/// KDV beyannamesi defterden üretilemiyordu.</para>
/// </summary>
[TestFixture]
public sealed class VatSettlementTests
{
    private static readonly DateTime Now = new(2026, 6, 30, 10, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => VatSettlementTests.Now;
    }

    private TestApplicationDbContext _db = null!;
    private LedgerService _ledger = null!;
    private VatSettlementService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        var clock = new FixedClock();

        var rates = new ExchangeRateService(
            _db, new HttpClient(), clock, NullLogger<ExchangeRateService>.Instance);

        _ledger = new LedgerService(_db, clock, rates, new TestNumberSequences(_db));
        await _ledger.ProvisionDefaultAccountsAsync();

        _service = new VatSettlementService(_db, _ledger, clock);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    /// <summary>Satış KDV'si: 120 borç / 391 alacak.</summary>
    private async Task SalesVatAsync(long amount, int month = 6)
    {
        await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.AccountsReceivable, ChartOfAccounts.CalculatedVat, amount,
            "Satış KDV", JournalEntryType.Revenue, new DateOnly(2026, month, 15)));

        await _db.SaveChangesAsync();
    }

    /// <summary>Alış KDV'si: 191 borç / 320 alacak.</summary>
    private async Task PurchaseVatAsync(long amount, int month = 6)
    {
        await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.DeductibleVat, ChartOfAccounts.AccountsPayable, amount,
            "Alış KDV", JournalEntryType.Expense, new DateOnly(2026, month, 10)));

        await _db.SaveChangesAsync();
    }

    private async Task<long> BalanceAsync(string code) =>
        (await _db.LedgerAccounts.SingleAsync(a => a.Code == code)).Balance;

    [Test]
    public async Task Hesaplanan_fazlaysa_odenecek_kdv_dogar()
    {
        await SalesVatAsync(20_000_00);
        await PurchaseVatAsync(8_000_00);

        var result = await _service.SettleAsync(2026, 6);

        Assert.Multiple(async () =>
        {
            Assert.That(result.Payable, Is.EqualTo(12_000_00));
            Assert.That(result.CarriedForward, Is.Zero);
            Assert.That(await BalanceAsync(ChartOfAccounts.TaxesPayable), Is.EqualTo(12_000_00));
        });
    }

    [Test]
    public async Task Mahsup_sonrasi_391_ve_191_sifirlanir()
    {
        // Asıl kusur buydu: iki hesap da ay sonunda şişik kalıyordu.
        await SalesVatAsync(20_000_00);
        await PurchaseVatAsync(8_000_00);

        await _service.SettleAsync(2026, 6);

        Assert.Multiple(async () =>
        {
            Assert.That(await BalanceAsync(ChartOfAccounts.CalculatedVat), Is.Zero);
            Assert.That(await BalanceAsync(ChartOfAccounts.DeductibleVat), Is.Zero);
        });
    }

    [Test]
    public async Task Indirilecek_fazlaysa_sonraki_aya_devreder()
    {
        await SalesVatAsync(5_000_00);
        await PurchaseVatAsync(9_000_00);

        var result = await _service.SettleAsync(2026, 6);

        Assert.Multiple(async () =>
        {
            Assert.That(result.CarriedForward, Is.EqualTo(4_000_00));
            Assert.That(result.Payable, Is.Zero);
            Assert.That(await BalanceAsync(ChartOfAccounts.CarriedForwardVat), Is.EqualTo(4_000_00));
            Assert.That(await BalanceAsync(ChartOfAccounts.TaxesPayable), Is.Zero,
                "devreden KDV varken ödenecek KDV doğmaz");
        });
    }

    [Test]
    public async Task Devreden_kdv_sonraki_ayda_indirime_katilir()
    {
        // Haziranda 4.000 devretti; temmuzda 10.000 hesaplanan, 1.000 indirilecek var.
        // Ödenecek = 10.000 − (1.000 + 4.000) = 5.000.
        await SalesVatAsync(5_000_00, month: 6);
        await PurchaseVatAsync(9_000_00, month: 6);
        await _service.SettleAsync(2026, 6);

        await SalesVatAsync(10_000_00, month: 7);
        await PurchaseVatAsync(1_000_00, month: 7);

        var july = await _service.SettleAsync(2026, 7);

        Assert.Multiple(async () =>
        {
            Assert.That(july.CarriedIn, Is.EqualTo(4_000_00));
            Assert.That(july.Payable, Is.EqualTo(5_000_00));
            Assert.That(await BalanceAsync(ChartOfAccounts.CarriedForwardVat), Is.Zero,
                "devreden KDV tüketildi");
        });
    }

    [Test]
    public async Task Onizleme_kayit_yazmaz()
    {
        await SalesVatAsync(20_000_00);
        await PurchaseVatAsync(8_000_00);

        var before = await _db.LedgerJournals.CountAsync();
        var preview = await _service.SettleAsync(2026, 6, post: false);
        var after = await _db.LedgerJournals.CountAsync();

        Assert.Multiple(() =>
        {
            Assert.That(preview.Payable, Is.EqualTo(12_000_00));
            Assert.That(preview.Posted, Is.False);
            Assert.That(after, Is.EqualTo(before));
        });
    }

    [Test]
    public async Task Ayni_donem_iki_kez_mahsuplastirilamaz()
    {
        await SalesVatAsync(20_000_00);
        await PurchaseVatAsync(8_000_00);

        await _service.SettleAsync(2026, 6);
        var second = await _service.SettleAsync(2026, 6);

        Assert.Multiple(() =>
        {
            Assert.That(second.Success, Is.False);
            Assert.That(second.Error, Does.Contain("zaten"));
        });
    }

    [Test]
    public async Task Hareketsiz_ay_kayit_uretmez()
    {
        var result = await _service.SettleAsync(2026, 6);

        Assert.Multiple(async () =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(await _db.LedgerJournals.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task Mahsup_mizani_bozmaz()
    {
        await SalesVatAsync(20_000_00);
        await PurchaseVatAsync(8_000_00);
        await _service.SettleAsync(2026, 6);

        var accounts = await _db.LedgerAccounts.ToListAsync();
        long net = 0;

        foreach (var account in accounts)
        {
            var d = await _db.LedgerJournals.Where(j => j.DebitAccountId == account.Id)
                .SumAsync(j => (long?)j.BaseAmount) ?? 0;
            var c = await _db.LedgerJournals.Where(j => j.CreditAccountId == account.Id)
                .SumAsync(j => (long?)j.BaseAmount) ?? 0;
            net += d - c;
        }

        Assert.That(net, Is.Zero);
    }

    [Test]
    public async Task Gecersiz_ay_reddedilir()
    {
        Assert.That((await _service.SettleAsync(2026, 13)).Success, Is.False);
    }
}

/// <summary>
/// Şüpheli alacak (VUK 323).
///
/// <para>Yaşlandırma 90+ kovayı gösteriyordu ama muhasebe aksiyonuna hiç bağlanmıyordu:
/// tahsili şüpheli alacak 120'de duruyor, karşılık ayrılmıyor ve dönem kârı gerçekte
/// olmayan bir alacakla şişiyordu.</para>
/// </summary>
[TestFixture]
public sealed class DoubtfulReceivableTests
{
    private static readonly DateTime Now = new(2026, 6, 30, 10, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => DoubtfulReceivableTests.Now;
    }

    private TestApplicationDbContext _db = null!;
    private LedgerService _ledger = null!;
    private InvoiceService _invoices = null!;
    private DoubtfulReceivableService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        var clock = new FixedClock();

        var rates = new ExchangeRateService(
            _db, new HttpClient(), clock, NullLogger<ExchangeRateService>.Instance);

        _ledger = new LedgerService(_db, clock, rates, new TestNumberSequences(_db));
        await _ledger.ProvisionDefaultAccountsAsync();

        var differences = new ExchangeDifferenceService(_db, _ledger, rates, clock);

        _invoices = new InvoiceService(
            _db, _ledger, rates, differences, new TestNumberSequences(_db),
            Options.Create(new EInvoiceSettings()), clock);

        _service = new DoubtfulReceivableService(_db, _ledger, clock);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<LedgerInvoice> RecognisedInvoiceAsync(long amount = 100_000_00)
    {
        var invoice = await _invoices.CreateAsync([new InvoiceLineInput("Taşıma hizmeti", amount)]);
        await _invoices.RecogniseRevenueAsync(invoice.Id);
        return invoice;
    }

    private async Task<long> BalanceAsync(string code) =>
        (await _db.LedgerAccounts.SingleAsync(a => a.Code == code)).Balance;

    [Test]
    public async Task Supheli_alacak_128_e_tasinir_ve_karsilik_ayrilir()
    {
        var invoice = await RecognisedInvoiceAsync();
        var balance = invoice.Balance;

        var result = await _service.MarkAsync(invoice.Id, "6 aydır tahsil edilemiyor.");

        Assert.That(result.Success, Is.True);

        Assert.Multiple(async () =>
        {
            Assert.That(await BalanceAsync(ChartOfAccounts.DoubtfulReceivables), Is.EqualTo(balance));
            Assert.That(await BalanceAsync(ChartOfAccounts.AccountsReceivable), Is.Zero,
                "alacak 120'den çıkmalı");
            Assert.That(await BalanceAsync(ChartOfAccounts.DoubtfulProvision), Is.EqualTo(balance));
            Assert.That(await BalanceAsync(ChartOfAccounts.ProvisionExpenses), Is.EqualTo(balance),
                "karşılık gider yazılmalı; yoksa dönem kârı şişik kalır");
        });
    }

    [Test]
    public async Task Kismi_karsilik_ayrilabilir()
    {
        // Teminatlı kısım için karşılık ayrılmaz.
        var invoice = await RecognisedInvoiceAsync();

        await _service.MarkAsync(invoice.Id, "Teminatın üstü tahsil edilemiyor.", 40_000_00);

        Assert.Multiple(async () =>
        {
            Assert.That(invoice.ProvisionAmount, Is.EqualTo(40_000_00));
            Assert.That(await BalanceAsync(ChartOfAccounts.ProvisionExpenses), Is.EqualTo(40_000_00));
            Assert.That(await BalanceAsync(ChartOfAccounts.DoubtfulReceivables),
                Is.EqualTo(invoice.Balance), "alacağın tamamı 128'e taşınır");
        });
    }

    [Test]
    public async Task Karsilik_alacagi_asamaz()
    {
        var invoice = await RecognisedInvoiceAsync(50_000_00);

        await _service.MarkAsync(invoice.Id, "Gerekçe", 999_999_00);

        Assert.That(invoice.ProvisionAmount, Is.EqualTo(invoice.Balance));
    }

    [Test]
    public async Task Tahakkuk_edilmemis_fatura_supheliye_alinmaz()
    {
        var invoice = await _invoices.CreateAsync([new InvoiceLineInput("Taşıma", 10_000_00)]);

        var result = await _service.MarkAsync(invoice.Id, "Gerekçe");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("Gelir tahakkuku"));
        });
    }

    [Test]
    public async Task Ayni_fatura_iki_kez_supheli_yapilmaz()
    {
        var invoice = await RecognisedInvoiceAsync();
        await _service.MarkAsync(invoice.Id, "Gerekçe");

        Assert.That((await _service.MarkAsync(invoice.Id, "Yine")).Success, Is.False);
    }

    [Test]
    public async Task Tahsilat_karsiligi_cozer()
    {
        var invoice = await RecognisedInvoiceAsync();
        await _service.MarkAsync(invoice.Id, "Gerekçe");

        var result = await _service.RecoverAsync(invoice.Id, 40_000_00);

        Assert.That(result.Success, Is.True);

        Assert.Multiple(async () =>
        {
            Assert.That(await BalanceAsync(ChartOfAccounts.Bank), Is.EqualTo(40_000_00));
            Assert.That(await BalanceAsync(ChartOfAccounts.ReversedProvisions), Is.EqualTo(40_000_00),
                "karşılık gelir olarak çözülür; geçmiş dönemin gideri silinmez");
            Assert.That(invoice.ProvisionAmount, Is.EqualTo(80_000_00));
        });
    }

    [Test]
    public async Task Tamami_tahsil_edilince_supheli_olmaktan_cikar()
    {
        var invoice = await RecognisedInvoiceAsync();
        await _service.MarkAsync(invoice.Id, "Gerekçe");

        await _service.RecoverAsync(invoice.Id, invoice.Balance);

        Assert.Multiple(async () =>
        {
            Assert.That(invoice.IsDoubtful, Is.False);
            Assert.That(await BalanceAsync(ChartOfAccounts.DoubtfulReceivables), Is.Zero);
            Assert.That(await BalanceAsync(ChartOfAccounts.DoubtfulProvision), Is.Zero);
        });
    }

    [Test]
    public async Task Kayittan_dusme_yeni_gider_dogurmaz()
    {
        // Karşılık ayrılırken zaten gider yazıldı; ikinci kez giderleştirmek dönem kârını
        // çifte düşürürdü.
        var invoice = await RecognisedInvoiceAsync();
        await _service.MarkAsync(invoice.Id, "Gerekçe");

        var expenseBefore = await BalanceAsync(ChartOfAccounts.ProvisionExpenses);
        await _service.WriteOffAsync(invoice.Id);

        Assert.Multiple(async () =>
        {
            Assert.That(await BalanceAsync(ChartOfAccounts.ProvisionExpenses), Is.EqualTo(expenseBefore));
            Assert.That(await BalanceAsync(ChartOfAccounts.DoubtfulReceivables), Is.Zero);
            Assert.That(await BalanceAsync(ChartOfAccounts.DoubtfulProvision), Is.Zero);
            Assert.That(invoice.WrittenOffAt, Is.Not.Null);
        });
    }

    [Test]
    public async Task Karsilik_eksikken_kayittan_dusulemez()
    {
        // Kapatılmamış fark 128'de asılı kalırdı.
        var invoice = await RecognisedInvoiceAsync();
        await _service.MarkAsync(invoice.Id, "Gerekçe", 40_000_00);

        var result = await _service.WriteOffAsync(invoice.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("karşılığı"));
        });
    }

    [Test]
    public async Task Supheli_alacak_listelenir()
    {
        var first = await RecognisedInvoiceAsync();
        var second = await RecognisedInvoiceAsync();

        await _service.MarkAsync(first.Id, "Gerekçe");

        var list = await _service.ListAsync();

        Assert.Multiple(() =>
        {
            Assert.That(list, Has.Count.EqualTo(1));
            Assert.That(list[0].Id, Is.EqualTo(first.Id));
            Assert.That(second.IsDoubtful, Is.False);
        });
    }

    [Test]
    public async Task Supheli_alacak_akisi_mizani_bozmaz()
    {
        var invoice = await RecognisedInvoiceAsync();
        await _service.MarkAsync(invoice.Id, "Gerekçe");
        await _service.RecoverAsync(invoice.Id, 30_000_00);

        var accounts = await _db.LedgerAccounts.ToListAsync();
        long net = 0;

        foreach (var account in accounts)
        {
            var d = await _db.LedgerJournals.Where(j => j.DebitAccountId == account.Id)
                .SumAsync(j => (long?)j.BaseAmount) ?? 0;
            var c = await _db.LedgerJournals.Where(j => j.CreditAccountId == account.Id)
                .SumAsync(j => (long?)j.BaseAmount) ?? 0;
            net += d - c;
        }

        Assert.That(net, Is.Zero);
    }
}
