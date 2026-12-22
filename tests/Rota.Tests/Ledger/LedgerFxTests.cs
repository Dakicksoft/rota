using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Yevmiyenin döviz davranışı.
///
/// <para>Buradaki asıl mesele şu: bakiye tutarın kendisinden değil, <b>TL karşılığından</b>
/// yürümeli. Aksi hâlde 1.000 USD ile 1.000 TL aynı hesapta toplanır ve mizan sessizce
/// yanlış çıkar.</para>
/// </summary>
[TestFixture]
public sealed class LedgerFxTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => LedgerFxTests.Now;
    }

    private TestApplicationDbContext _db = null!;
    private LedgerService _ledger = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();

        var rates = new ExchangeRateService(
            _db, new HttpClient(), new FixedClock(), NullLogger<ExchangeRateService>.Instance);

        _ledger = new LedgerService(_db, new FixedClock(), rates, new TestNumberSequences(_db));
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task SeedRateAsync(string currency, DateOnly date, decimal buying)
    {
        _db.ExchangeRates.Add(ExchangeRate.Create(currency, date, buying));
        await _db.SaveChangesAsync();
    }

    [Test]
    public async Task Yerel_para_kaydinda_tl_karsiligi_tutarin_kendisidir()
    {
        var journal = await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.Bank, ChartOfAccounts.AccountsReceivable, 100_000,
            "Tahsilat", EntryDate: Today));

        Assert.Multiple(() =>
        {
            Assert.That(journal.BaseAmount, Is.EqualTo(100_000));
            Assert.That(journal.ExchangeRate, Is.EqualTo(1m));
        });
    }

    [Test]
    public async Task Doviz_kaydi_gunun_kuruyla_cevrilir()
    {
        await SeedRateAsync("USD", Today, 34.1234m);

        var journal = await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.Bank, ChartOfAccounts.AccountsReceivable, 100_000,
            "USD tahsilat", Currency: "USD", EntryDate: Today));

        Assert.Multiple(() =>
        {
            Assert.That(journal.Amount, Is.EqualTo(100_000), "döviz tutarı olduğu gibi durur");
            Assert.That(journal.BaseAmount, Is.EqualTo(3_412_340));
            Assert.That(journal.ExchangeRate, Is.EqualTo(34.1234m));
        });
    }

    [Test]
    public async Task Hesap_bakiyesi_tl_karsiligindan_yurur()
    {
        await SeedRateAsync("USD", Today, 34m);

        await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.Bank, ChartOfAccounts.AccountsReceivable, 100_000,
            "USD tahsilat", Currency: "USD", EntryDate: Today));

        await _db.SaveChangesAsync();
        var bank = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.Bank);

        Assert.That(bank.Balance, Is.EqualTo(3_400_000), "1.000 USD, 1.000 TL değildir");
    }

    [Test]
    public async Task Belgenin_kendi_kuru_gunun_kurunu_gecer()
    {
        // Fatura kesildiği gün donmuş kur, tahsilat gününün kurundan önce gelir.
        await SeedRateAsync("USD", Today, 35m);

        var journal = await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.AccountsReceivable, ChartOfAccounts.DomesticSales, 100_000,
            "Fatura", Currency: "USD", EntryDate: Today, ExchangeRate: 34m));

        Assert.That(journal.BaseAmount, Is.EqualTo(3_400_000));
    }

    [Test]
    public async System.Threading.Tasks.Task Kur_yoksa_doviz_kaydi_yazilmaz()
    {
        // Uydurma kurla yazılan kayıt aylar sonra fark edilir; işlem burada durmalı.
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
                ChartOfAccounts.Bank, ChartOfAccounts.AccountsReceivable, 100_000,
                "USD tahsilat", Currency: "USD", EntryDate: Today)));

        Assert.That(exception!.Message, Does.Contain("USD kuru bulunamadı"));
    }

    [Test]
    public async Task Bakiye_yeniden_hesabi_da_tl_karsiligini_kullanir()
    {
        await SeedRateAsync("USD", Today, 34m);

        await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.Bank, ChartOfAccounts.AccountsReceivable, 100_000,
            "USD tahsilat", Currency: "USD", EntryDate: Today));

        await _db.SaveChangesAsync();
        var bank = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.Bank);

        var recalculated = await _ledger.RecalculateBalanceAsync(bank.Id);

        Assert.That(recalculated, Is.EqualTo(3_400_000));
    }

    [Test]
    public void Kambiyo_hesaplari_planda_tanimli()
    {
        var codes = ChartOfAccounts.Defaults.ToDictionary(d => d.Code, d => d.Type);

        Assert.Multiple(() =>
        {
            Assert.That(codes[ChartOfAccounts.ForeignExchangeGains], Is.EqualTo(AccountType.Revenue));
            Assert.That(codes[ChartOfAccounts.ForeignExchangeLosses], Is.EqualTo(AccountType.Expense));
        });
    }
}
