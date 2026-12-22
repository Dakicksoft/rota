using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Application.Features.Ledger.Reports;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Mali raporların döviz davranışı. Rapor katmanı yevmiyenin kendi para birimindeki
/// tutarını toplarsa 1.000 USD ile 1.000 TL aynı kolonda birikir ve mizan anlamını
/// yitirir; bakiye önbelleğiyle rapor arasında yapısal fark doğar.
/// </summary>
[TestFixture]
public sealed class LedgerReportCurrencyTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => LedgerReportCurrencyTests.Now;
    }

    private TestApplicationDbContext _db = null!;
    private LedgerService _ledger = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();

        var rates = new ExchangeRateService(
            _db, new HttpClient(), new FixedClock(), NullLogger<ExchangeRateService>.Instance);

        _ledger = new LedgerService(_db, new FixedClock(), rates, new TestNumberSequences(_db));

        _db.ExchangeRates.Add(ExchangeRate.Create("USD", Today, 40m));
        await _db.SaveChangesAsync();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task PostAsync(string debit, string credit, long amount, string currency = "TRY")
    {
        await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            debit, credit, amount, "Test", Currency: currency, EntryDate: Today));

        await _db.SaveChangesAsync();
    }

    private async Task<IReadOnlyList<TrialBalanceRow>> TrialBalanceAsync() =>
        (await new GetTrialBalanceHandler(_db).Handle(new GetTrialBalanceQuery(), default)).Rows;

    private async Task<GeneralLedgerResult> GeneralLedgerAsync(string code) =>
        await new GetGeneralLedgerHandler(_db).Handle(new GetGeneralLedgerQuery(code), default)
        ?? throw new InvalidOperationException("Hesap bulunamadı.");

    [Test]
    public async Task Mizan_dovizli_kaydi_tl_karsiligiyla_toplar()
    {
        // 1.000 USD × 40 = 40.000 TL. Rapor 1.000 gösterirse orijinal tutarı topluyordur.
        await PostAsync(ChartOfAccounts.Bank, ChartOfAccounts.AccountsReceivable, 1_000_00, "USD");

        var report = await TrialBalanceAsync();
        var bank = report.Single(r => r.Code == ChartOfAccounts.Bank);

        Assert.That(bank.Debit, Is.EqualTo(40_000_00));
    }

    [Test]
    public async Task Mizan_bakiye_onbellegiyle_ayni_sonucu_verir()
    {
        // Asıl değişmez bu: rapor ile LedgerAccount.Balance aynı alanı toplamalı.
        await PostAsync(ChartOfAccounts.Bank, ChartOfAccounts.AccountsReceivable, 1_000_00, "USD");
        await PostAsync(ChartOfAccounts.Bank, ChartOfAccounts.DomesticSales, 5_000_00);

        var report = await TrialBalanceAsync();
        var reported = report.Single(r => r.Code == ChartOfAccounts.Bank).Balance;

        var cached = (await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.Bank)).Balance;

        Assert.That(reported, Is.EqualTo(cached));
        Assert.That(reported, Is.EqualTo(45_000_00));
    }

    [Test]
    public async Task Mizan_borc_ve_alacak_toplamlari_esittir()
    {
        // Çift taraflı kaydın değişmezi: dövizli kayıt karışsa bile mizan dengede kalmalı.
        await PostAsync(ChartOfAccounts.Bank, ChartOfAccounts.AccountsReceivable, 1_000_00, "USD");
        await PostAsync(ChartOfAccounts.AccountsReceivable, ChartOfAccounts.DomesticSales, 7_500_00);

        var report = await TrialBalanceAsync();

        Assert.That(report.Sum(r => r.Debit), Is.EqualTo(report.Sum(r => r.Credit)));
    }

    [Test]
    public async Task Defter_i_kebir_yuruyen_bakiyeyi_tl_karsiligindan_isler()
    {
        await PostAsync(ChartOfAccounts.Bank, ChartOfAccounts.AccountsReceivable, 1_000_00, "USD");

        var ledger = await GeneralLedgerAsync(ChartOfAccounts.Bank);

        Assert.That(ledger.ClosingBalance, Is.EqualTo(40_000_00));
        Assert.That(ledger.Entries[0].Debit, Is.EqualTo(40_000_00));
    }

    [Test]
    public async Task Defter_i_kebir_dovizli_satirda_orijinal_tutari_da_tasir()
    {
        await PostAsync(ChartOfAccounts.Bank, ChartOfAccounts.AccountsReceivable, 1_000_00, "USD");
        await PostAsync(ChartOfAccounts.Bank, ChartOfAccounts.DomesticSales, 5_000_00);

        var entries = (await GeneralLedgerAsync(ChartOfAccounts.Bank)).Entries;

        var foreign = entries.Single(e => e.Currency is not null);
        var local = entries.Single(e => e.Currency is null);

        Assert.Multiple(() =>
        {
            Assert.That(foreign.OriginalAmount, Is.EqualTo(1_000_00), "işlemin kendi tutarı");
            Assert.That(foreign.Currency, Is.EqualTo("USD"));
            Assert.That(local.OriginalAmount, Is.Null, "yerel kayıtta ek bilgi taşınmaz");
        });
    }
}
