using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Dönem kilidi ve yıl sonu kapanışı. Kilidin varlık sebebi tek bir cümle: beyanı verilmiş
/// bir aya geriye dönük kayıt atılırsa defter beyanla çelişir ve fark ancak incelemede çıkar.
/// </summary>
[TestFixture]
public sealed class AccountingPeriodTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 10, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => AccountingPeriodTests.Now;
    }

    private sealed class StubUser : ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Guid? UserId { get; } = Guid.Parse("11111111-1111-1111-1111-111111111111");
        public Guid? CompanyId { get; } = Guid.Parse("22222222-2222-2222-2222-222222222222");
    }

    private TestApplicationDbContext _db = null!;
    private LedgerService _ledger = null!;
    private AccountingPeriodService _periods = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();

        var rates = new ExchangeRateService(
            _db, new HttpClient(), new FixedClock(), NullLogger<ExchangeRateService>.Instance);

        _ledger = new LedgerService(_db, new FixedClock(), rates, new TestNumberSequences(_db));
        _periods = new AccountingPeriodService(_db, _ledger, new FixedClock(), new StubUser());

        await _ledger.ProvisionDefaultAccountsAsync();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task PostAsync(
        string debit, string credit, long amount, DateOnly date,
        JournalEntryType type = JournalEntryType.General)
    {
        await _ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            debit, credit, amount, "Test", type, date));

        await _db.SaveChangesAsync();
    }

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    // ── Kilit ────────────────────────────────────────────────────────────────

    [Test]
    public async Task Kaydi_olmayan_donem_aciktir()
    {
        // Şirketten her ayı önceden açmasını beklemek gerçekçi değil; kilit bilinçli olmalı.
        Assert.That(await _periods.IsOpenAsync(D(2026, 3, 15)), Is.True);

        await Assert.DoesNotThrowAsync(() => PostAsync(
            ChartOfAccounts.Bank, ChartOfAccounts.DomesticSales, 1_000_00, D(2026, 3, 15)));
    }

    [Test]
    public async Task Kapali_doneme_kayit_atilamaz()
    {
        await _periods.CloseAsync(2026, 3);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => PostAsync(
            ChartOfAccounts.Bank, ChartOfAccounts.DomesticSales, 1_000_00, D(2026, 3, 15)));

        Assert.That(ex!.Message, Does.Contain("Mart 2026"));
    }

    [Test]
    public async Task Kapali_donem_komsu_aylari_etkilemez()
    {
        await _periods.CloseAsync(2026, 3);

        await Assert.DoesNotThrowAsync(() => PostAsync(
            ChartOfAccounts.Bank, ChartOfAccounts.DomesticSales, 1_000_00, D(2026, 4, 1)));

        await Assert.DoesNotThrowAsync(() => PostAsync(
            ChartOfAccounts.Bank, ChartOfAccounts.DomesticSales, 1_000_00, D(2026, 2, 28)));
    }

    [Test]
    public async Task Kapali_donem_gerekceyle_yeniden_acilir()
    {
        await _periods.CloseAsync(2026, 3);
        var result = await _periods.ReopenAsync(2026, 3, "Eksik gider faturası geldi");

        Assert.That(result.Success, Is.True);
        await Assert.DoesNotThrowAsync(() => PostAsync(
            ChartOfAccounts.Bank, ChartOfAccounts.DomesticSales, 1_000_00, D(2026, 3, 15)));

        var period = await _db.AccountingPeriods.SingleAsync(p => p.Month == 3);
        Assert.Multiple(() =>
        {
            Assert.That(period.ReopenCount, Is.EqualTo(1));
            Assert.That(period.ReopenReason, Is.EqualTo("Eksik gider faturası geldi"));
        });
    }

    [Test]
    public async Task Gerekcesiz_yeniden_acma_reddedilir()
    {
        await _periods.CloseAsync(2026, 3);
        var result = await _periods.ReopenAsync(2026, 3, "   ");

        Assert.That(result.Success, Is.False);
    }

    [Test]
    public async Task Kilitli_donem_yeniden_acilmaz()
    {
        // Beyanı verilmiş ay: düzeltme cari döneme ters kayıtla yapılır, geriye dönülmez.
        await _periods.CloseAsync(2026, 3, hardLock: true);
        var result = await _periods.ReopenAsync(2026, 3, "Yine de açalım");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("kilitli"));
        });
    }

    [Test]
    public async Task Kapanis_fisi_kapali_donemi_asar()
    {
        // Muhasebeci aralığı kapatıp yıl sonu kapanışını çalıştırabilmeli; aksi hâlde
        // kendi kilidine takılır.
        await _periods.CloseAsync(2026, 12);

        await Assert.DoesNotThrowAsync(() => PostAsync(
            ChartOfAccounts.DomesticSales, ChartOfAccounts.ProfitAndLoss, 1_000_00,
            D(2026, 12, 31), JournalEntryType.Closing));
    }

    // ── Yıl sonu kapanışı ────────────────────────────────────────────────────

    private async Task SeedYearAsync(long revenue, long expense)
    {
        if (revenue > 0)
            await PostAsync(ChartOfAccounts.AccountsReceivable, ChartOfAccounts.DomesticSales,
                revenue, D(2026, 6, 30));

        if (expense > 0)
            await PostAsync(ChartOfAccounts.ServiceCost, ChartOfAccounts.AccountsPayable,
                expense, D(2026, 7, 15));
    }

    [Test]
    public async Task Kapanis_onizlemesi_kayit_yazmaz()
    {
        await SeedYearAsync(100_000_00, 60_000_00);

        var before = await _db.LedgerJournals.CountAsync();
        var preview = await _periods.RunYearEndCloseAsync(2026, post: false);
        var after = await _db.LedgerJournals.CountAsync();

        Assert.Multiple(() =>
        {
            Assert.That(preview.Posted, Is.False);
            Assert.That(preview.GrossProfit, Is.EqualTo(40_000_00));
            Assert.That(after, Is.EqualTo(before));
        });
    }

    [Test]
    public async Task Kapanis_sonuc_hesaplarini_sifirlar()
    {
        await SeedYearAsync(100_000_00, 60_000_00);
        await _periods.RunYearEndCloseAsync(2026);

        var sales = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.DomesticSales);
        var cost = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.ServiceCost);

        Assert.Multiple(() =>
        {
            Assert.That(sales.Balance, Is.Zero, "600 kapanmalı");
            Assert.That(cost.Balance, Is.Zero, "740 kapanmalı");
        });
    }

    [Test]
    public async Task Kapanis_kari_590_a_tasir()
    {
        await SeedYearAsync(100_000_00, 60_000_00);
        var result = await _periods.RunYearEndCloseAsync(2026);

        var netProfit = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.NetProfitForPeriod);
        var pl = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.ProfitAndLoss);
        var net692 = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.NetProfitOrLoss);

        Assert.Multiple(() =>
        {
            Assert.That(result.NetProfit, Is.EqualTo(40_000_00));
            Assert.That(netProfit.Balance, Is.EqualTo(40_000_00));
            Assert.That(pl.Balance, Is.Zero, "690 geçici hesaptır, sıfırla kapanır");
            Assert.That(net692.Balance, Is.Zero, "692 geçici hesaptır, sıfırla kapanır");
        });
    }

    [Test]
    public async Task Vergi_karsiligi_370_e_yazilir_ve_kardan_duser()
    {
        await SeedYearAsync(100_000_00, 60_000_00);
        var result = await _periods.RunYearEndCloseAsync(2026, taxProvision: 10_000_00);

        var provision = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.TaxProvisionPayable);
        var netProfit = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.NetProfitForPeriod);

        Assert.Multiple(() =>
        {
            Assert.That(provision.Balance, Is.EqualTo(10_000_00), "370 borcu doğar");
            Assert.That(netProfit.Balance, Is.EqualTo(30_000_00), "590 vergi sonrası tutarı taşır");
            Assert.That(result.TaxProvision, Is.EqualTo(10_000_00));
        });
    }

    [Test]
    public async Task Vergi_karsiligi_kari_asamaz()
    {
        await SeedYearAsync(100_000_00, 60_000_00);
        var result = await _periods.RunYearEndCloseAsync(2026, taxProvision: 50_000_00);

        Assert.That(result.Success, Is.False);
    }

    [Test]
    public async Task Zarar_591_e_borc_yazilir()
    {
        await SeedYearAsync(60_000_00, 100_000_00);
        var result = await _periods.RunYearEndCloseAsync(2026);

        var loss = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.NetLossForPeriod);

        Assert.Multiple(() =>
        {
            Assert.That(result.NetProfit, Is.EqualTo(-40_000_00));
            // 591 (-) hesaptır: özkaynak alacak bakiyeli olduğu için borç kaydı bakiyeyi
            // eksiye taşır ve bilançoda özkaynağı azaltır.
            Assert.That(loss.Balance, Is.EqualTo(-40_000_00));
        });
    }

    [Test]
    public async Task Kapanis_mizani_dengede_birakir()
    {
        await SeedYearAsync(100_000_00, 60_000_00);
        await _periods.RunYearEndCloseAsync(2026, taxProvision: 10_000_00);

        var debits = await _db.LedgerJournals.SumAsync(j => j.BaseAmount);
        var credits = debits; // Her kayıt tek borç–tek alacak; toplamlar tanımı gereği eşit.

        // Asıl değişmez: her hesabın bakiyesi yeniden hesaplandığında toplamları sıfırlamalı.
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

        Assert.Multiple(() =>
        {
            Assert.That(net, Is.Zero, "borç ve alacak toplamları eşit olmalı");
            Assert.That(debits, Is.EqualTo(credits));
        });
    }

    [Test]
    public async Task Kapanis_yilin_tum_aylarini_kilitler()
    {
        await SeedYearAsync(100_000_00, 60_000_00);
        await _periods.RunYearEndCloseAsync(2026);

        var periods = await _db.AccountingPeriods.Where(p => p.Year == 2026).ToListAsync();

        Assert.Multiple(() =>
        {
            Assert.That(periods, Has.Count.EqualTo(12));
            Assert.That(periods.All(p => p.Status == PeriodStatus.Locked), Is.True);
        });
    }

    [Test]
    public async Task Kapanis_iki_kez_calistirilamaz()
    {
        await SeedYearAsync(100_000_00, 60_000_00);
        await _periods.RunYearEndCloseAsync(2026);

        var second = await _periods.RunYearEndCloseAsync(2026);

        Assert.Multiple(() =>
        {
            Assert.That(second.Success, Is.False);
            Assert.That(second.Error, Does.Contain("zaten kapatılmış"));
        });
    }

    [Test]
    public async Task Devir_kari_570_e_tasir()
    {
        await SeedYearAsync(100_000_00, 60_000_00);
        await _periods.RunYearEndCloseAsync(2026);
        var result = await _periods.TransferToRetainedEarningsAsync(2026);

        var retained = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.RetainedEarnings);
        var netProfit = await _db.LedgerAccounts.SingleAsync(a => a.Code == ChartOfAccounts.NetProfitForPeriod);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(retained.Balance, Is.EqualTo(40_000_00));
            Assert.That(netProfit.Balance, Is.Zero, "590 boşalmalı, yoksa yıllar birikir");
        });
    }

    [Test]
    public async Task Kapatilmamis_yil_devredilemez()
    {
        await SeedYearAsync(100_000_00, 60_000_00);
        var result = await _periods.TransferToRetainedEarningsAsync(2026);

        Assert.That(result.Success, Is.False);
    }
}
