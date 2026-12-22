using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Kur farkının muhasebeleşmesi ve dönem sonu değerlemesi.
/// </summary>
[TestFixture]
public sealed class ExchangeDifferenceServiceTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => ExchangeDifferenceServiceTests.Now;
    }

    private sealed class RecordingLedger : ILedgerService
    {
        public List<JournalEntryRequest> Entries { get; } = [];

        public Task<LedgerJournal> CreateJournalEntryAsync(
            JournalEntryRequest request, CancellationToken cancellationToken = default)
        {
            Entries.Add(request);
            return Task.FromResult(LedgerJournal.Create(
                $"YEV-{Entries.Count:00000}", Guid.NewGuid(), Guid.NewGuid(), request.Amount,
                request.EntryDate ?? Today, request.Type, request.Description));
        }

        public Task<LedgerAccount> GetOrCreateAccountAsync(string code, CancellationToken ct = default) =>
            Task.FromResult(LedgerAccount.Create(code, code, AccountType.Asset));

        public Task<int> ProvisionDefaultAccountsAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task<long> RecalculateBalanceAsync(Guid accountId, CancellationToken ct = default) =>
            Task.FromResult(0L);
    }

    private TestApplicationDbContext _db = null!;
    private RecordingLedger _ledger = null!;
    private ExchangeRateService _rates = null!;
    private ExchangeDifferenceService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _ledger = new RecordingLedger();
        _rates = new ExchangeRateService(
            _db, new HttpClient(), new FixedClock(), NullLogger<ExchangeRateService>.Instance);

        _service = new ExchangeDifferenceService(_db, _ledger, _rates, new FixedClock());
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task SeedRateAsync(string currency, DateOnly date, decimal buying)
    {
        _db.ExchangeRates.Add(ExchangeRate.Create(currency, date, buying));
        await _db.SaveChangesAsync();
    }

    private async Task<LedgerInvoice> SeedInvoiceAsync(
        string number, string currency, long amount, decimal bookedRate, string customerName = "Anadolu")
    {
        var customer = Contact.Create(customerName, "customer");
        _db.Contacts.Add(customer);

        var invoice = LedgerInvoice.Create(number, Today.AddDays(-30), customer.Id, "contact",
            dueDate: Today.AddDays(15), currency: currency);

        invoice.Recalculate([LedgerInvoiceItem.Create(invoice.Id, "Taşıma", amount, taxRate: 0)]);
        invoice.MarkSent(Now.AddDays(-30));
        invoice.SetExchangeRate(bookedRate);

        _db.LedgerInvoices.Add(invoice);
        await _db.SaveChangesAsync();

        return invoice;
    }

    // ── Tahsilat kur farkı ──────────────────────────────────────────────────────

    [Test]
    public async Task Kur_yukselince_alacakta_kambiyo_kari_yazilir()
    {
        var difference = await _service.RecordSettlementAsync(
            Guid.NewGuid(), "invoice", "FTR-1", "USD", 100_000, 34m, 35m,
            ExposureKind.Receivable, Today);

        var entry = _ledger.Entries.Single();

        Assert.That(difference!.IsGain, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.AccountsReceivable));
            Assert.That(entry.CreditAccountCode, Is.EqualTo(ChartOfAccounts.ForeignExchangeGains));
            Assert.That(entry.Amount, Is.EqualTo(100_000));
            Assert.That(entry.Currency, Is.EqualTo("TRY"), "fark zaten TL cinsindendir");
        });
    }

    [Test]
    public async Task Kur_dususunde_kambiyo_zarari_yazilir()
    {
        await _service.RecordSettlementAsync(
            Guid.NewGuid(), "invoice", "FTR-1", "USD", 100_000, 35m, 34m,
            ExposureKind.Receivable, Today);

        var entry = _ledger.Entries.Single();

        Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.ForeignExchangeLosses));
        Assert.That(entry.CreditAccountCode, Is.EqualTo(ChartOfAccounts.AccountsReceivable));
    }

    [Test]
    public async Task Kur_degismediyse_kayit_uretilmez()
    {
        var difference = await _service.RecordSettlementAsync(
            Guid.NewGuid(), "invoice", "FTR-1", "USD", 100_000, 34m, 34m,
            ExposureKind.Receivable, Today);

        Assert.That(difference!.IsZero, Is.True);
        Assert.That(_ledger.Entries, Is.Empty);
    }

    [Test]
    public async Task Yerel_para_belgesinde_kur_farki_hesaplanmaz()
    {
        var difference = await _service.RecordSettlementAsync(
            Guid.NewGuid(), "invoice", "FTR-1", "TRY", 100_000, 1m, 1m,
            ExposureKind.Receivable, Today);

        Assert.That(difference, Is.Null);
        Assert.That(_ledger.Entries, Is.Empty);
    }

    // ── Dönem sonu değerleme ────────────────────────────────────────────────────

    [Test]
    public async Task Onizleme_kayit_yazmaz()
    {
        await SeedInvoiceAsync("FTR-1", "USD", 100_000, 34m);
        await SeedRateAsync("USD", Today, 35m);

        var result = await _service.RevalueAsync(Today);

        Assert.Multiple(() =>
        {
            Assert.That(result.Lines, Has.Count.EqualTo(1));
            Assert.That(result.TotalGain, Is.EqualTo(100_000));
            Assert.That(result.Posted, Is.Zero);
            Assert.That(_ledger.Entries, Is.Empty);
        });
    }

    [Test]
    public async Task Degerleme_muhasebelesince_belgenin_kuru_ilerler()
    {
        var invoice = await SeedInvoiceAsync("FTR-1", "USD", 100_000, 34m);
        await SeedRateAsync("USD", Today, 35m);

        await _service.RevalueAsync(Today, post: true);
        var reloaded = await _db.LedgerInvoices.SingleAsync(i => i.Id == invoice.Id);

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.Entries, Has.Count.EqualTo(1));
            Assert.That(reloaded.RevaluedRate, Is.EqualTo(35m));
            Assert.That(reloaded.RevaluedAt, Is.EqualTo(Today));
            Assert.That(reloaded.ExchangeRate, Is.EqualTo(34m), "kayıt kuru değişmez");
        });
    }

    [Test]
    public async Task Ayni_donem_iki_kez_degerlenirse_ikinci_kez_kayit_yazilmaz()
    {
        // Değerleme kaldığı kurdan devam eder; tekrar çalıştırmak farkı iki katına çıkarmaz.
        await SeedInvoiceAsync("FTR-1", "USD", 100_000, 34m);
        await SeedRateAsync("USD", Today, 35m);

        await _service.RevalueAsync(Today, post: true);
        var second = await _service.RevalueAsync(Today, post: true);

        Assert.That(second.Posted, Is.Zero);
        Assert.That(_ledger.Entries, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Yerel_para_faturasi_degerlemeye_girmez()
    {
        await SeedInvoiceAsync("FTR-1", "TRY", 100_000, 1m);

        var result = await _service.RevalueAsync(Today);

        Assert.That(result.Lines, Is.Empty);
    }

    [Test]
    public async Task Kapali_fatura_degerlemeye_girmez()
    {
        var invoice = await SeedInvoiceAsync("FTR-1", "USD", 100_000, 34m);
        invoice.RecordPayment(invoice.Total, Now);
        await _db.SaveChangesAsync();
        await SeedRateAsync("USD", Today, 35m);

        Assert.That((await _service.RevalueAsync(Today)).Lines, Is.Empty);
    }

    [Test]
    public async Task Kuru_olmayan_para_birimi_atlanir_ve_raporlanir()
    {
        // Sessizce atlamak dönem sonunda eksik değerleme demektir; kullanıcı görmeli.
        await SeedInvoiceAsync("FTR-1", "GBP", 100_000, 40m);

        var result = await _service.RevalueAsync(Today);

        Assert.Multiple(() =>
        {
            Assert.That(result.Lines, Is.Empty);
            Assert.That(result.Skipped, Has.Count.EqualTo(1));
            Assert.That(result.Skipped[0], Does.Contain("GBP"));
        });
    }

    [Test]
    public async Task Kar_ve_zarar_ayri_toplanir()
    {
        await SeedInvoiceAsync("FTR-1", "USD", 100_000, 34m, "Anadolu");
        await SeedInvoiceAsync("FTR-2", "EUR", 100_000, 38m, "Beta");
        await SeedRateAsync("USD", Today, 35m);
        await SeedRateAsync("EUR", Today, 37m);

        var result = await _service.RevalueAsync(Today);

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalGain, Is.EqualTo(100_000));
            Assert.That(result.TotalLoss, Is.EqualTo(100_000));
            Assert.That(result.Net, Is.Zero);
        });
    }

    [Test]
    public async Task Degerleme_hafta_sonunda_son_bultene_duser()
    {
        await SeedInvoiceAsync("FTR-1", "USD", 100_000, 34m);
        await SeedRateAsync("USD", Today.AddDays(-2), 35m);

        var result = await _service.RevalueAsync(Today);

        Assert.That(result.Lines, Has.Count.EqualTo(1));
        Assert.That(result.Lines[0].ValuationRate, Is.EqualTo(35m));
    }
}
