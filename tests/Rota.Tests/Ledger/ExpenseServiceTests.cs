using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Masraf fişinin ve avansın muhasebeleşmesi. Buradaki risk giderin iki kez yazılması
/// ya da avansın hiç kapanmaması.
/// </summary>
[TestFixture]
public sealed class ExpenseServiceTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);
    private static readonly Guid Approver = Guid.CreateVersion7();

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => ExpenseServiceTests.Now;
    }

    private sealed class StubUser : ICurrentUserAccessor
    {
        public ClaimsPrincipal? User => null;
        public Guid? UserId => Approver;
        public Guid? CompanyId => null;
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

        public JournalEntryRequest? For(string debit) =>
            Entries.FirstOrDefault(e => e.DebitAccountCode == debit);
    }

    private TestApplicationDbContext _db = null!;
    private RecordingLedger _ledger = null!;
    private ExpenseService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _ledger = new RecordingLedger();
        _service = new ExpenseService(_db, _ledger, new StubUser(), new TestNumberSequences(_db), new FixedClock());
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private static ExpenseLineInput OfficeLine(long net = 1_000_00, decimal vat = 0.20m) =>
        new(ExpenseCategory.Office, "Ofis kirası", Today, net, vat);

    private static ExpenseLineInput ReceiptLine(long net = 500_00) =>
        new(ExpenseCategory.Supplies, "Kırtasiye fişi", Today, net, 0.20m,
            ExpenseDocumentKind.Receipt);

    // ── Oluşturma ───────────────────────────────────────────────────────────────

    [Test]
    public async Task Fis_numarasi_yil_bazli_uretilir()
    {
        var first = await _service.CreateClaimAsync("Mayıs", Today, [OfficeLine()]);
        var second = await _service.CreateClaimAsync("Haziran", Today, [OfficeLine()]);

        Assert.Multiple(() =>
        {
            Assert.That(first.Number, Is.EqualTo("MSR-2026-0001"));
            Assert.That(second.Number, Is.EqualTo("MSR-2026-0002"));
        });
    }

    [Test]
    public async Task Toplamlar_kalemlerden_hesaplanir()
    {
        var claim = await _service.CreateClaimAsync("Mayıs", Today, [OfficeLine(), ReceiptLine()]);

        Assert.Multiple(() =>
        {
            Assert.That(claim.Subtotal, Is.EqualTo(1_500_00));
            Assert.That(claim.DeductibleVat, Is.EqualTo(200_00));
            Assert.That(claim.NonDeductibleVat, Is.EqualTo(100_00));
            Assert.That(claim.Total, Is.EqualTo(1_800_00));
        });
    }

    // ── Onay ve giderleştirme ───────────────────────────────────────────────────

    [Test]
    public async Task Onay_gider_ve_kdv_kaydini_yazar()
    {
        var claim = await _service.CreateClaimAsync("Mayıs", Today, [OfficeLine()]);
        await _service.SubmitAsync(claim.Id);

        var result = await _service.ApproveAsync(claim.Id);

        Assert.That(result.Success, Is.True);
        Assert.That(_ledger.Entries, Has.Count.EqualTo(2));

        var expense = _ledger.For(ChartOfAccounts.AdminExpenses);
        var vat = _ledger.For(ChartOfAccounts.DeductibleVat);

        Assert.Multiple(() =>
        {
            Assert.That(expense!.Amount, Is.EqualTo(1_000_00));
            Assert.That(expense.CreditAccountCode, Is.EqualTo(ChartOfAccounts.EmployeePayables));
            Assert.That(vat!.Amount, Is.EqualTo(200_00));
        });
    }

    [Test]
    public async Task Indirilemeyen_kdv_gidere_eklenir()
    {
        // İndirilemeyen KDV varlık değildir; 191'e yazmak mizanı şişirir.
        var claim = await _service.CreateClaimAsync("Mayıs", Today, [ReceiptLine()]);
        await _service.SubmitAsync(claim.Id);
        await _service.ApproveAsync(claim.Id);

        var expense = _ledger.For(ChartOfAccounts.AdminExpenses);

        Assert.Multiple(() =>
        {
            Assert.That(expense!.Amount, Is.EqualTo(600_00), "500 net + 100 indirilemeyen KDV");
            Assert.That(_ledger.For(ChartOfAccounts.DeductibleVat), Is.Null);
        });
    }

    [Test]
    public async Task Farkli_kategoriler_ayri_hesaplara_yazilir()
    {
        var claim = await _service.CreateClaimAsync("Karma", Today, [
            OfficeLine(1_000_00),
            new ExpenseLineInput(ExpenseCategory.Fuel, "Jeneratör mazotu", Today, 2_000_00),
            new ExpenseLineInput(ExpenseCategory.Marketing, "Fuar standı", Today, 3_000_00),
        ]);

        await _service.SubmitAsync(claim.Id);
        await _service.ApproveAsync(claim.Id);

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.For(ChartOfAccounts.AdminExpenses)!.Amount, Is.EqualTo(1_000_00));
            Assert.That(_ledger.For(ChartOfAccounts.ServiceCost)!.Amount, Is.EqualTo(2_000_00));
            Assert.That(_ledger.For(ChartOfAccounts.MarketingExpenses)!.Amount, Is.EqualTo(3_000_00));
        });
    }

    [Test]
    public async Task Onaya_gonderilmemis_fis_onaylanamaz()
    {
        var claim = await _service.CreateClaimAsync("Mayıs", Today, [OfficeLine()]);

        var result = await _service.ApproveAsync(claim.Id);

        Assert.That(result.Success, Is.False);
        Assert.That(_ledger.Entries, Is.Empty);
    }

    [Test]
    public async Task Sirket_odediyse_fis_onayla_kapanir()
    {
        var claim = await _service.CreateClaimAsync(
            "Banka ödemesi", Today, [OfficeLine()], ExpensePaymentMethod.CompanyBank);

        await _service.SubmitAsync(claim.Id);
        await _service.ApproveAsync(claim.Id);

        var reloaded = await _db.ExpenseClaims.SingleAsync(c => c.Id == claim.Id);

        Assert.Multiple(() =>
        {
            Assert.That(reloaded.Status, Is.EqualTo(ExpenseClaimStatus.Settled));
            Assert.That(_ledger.For(ChartOfAccounts.AdminExpenses)!.CreditAccountCode,
                Is.EqualTo(ChartOfAccounts.Bank));
        });
    }

    [Test]
    public async Task Sirket_odemesinde_geri_odeme_reddedilir()
    {
        var claim = await _service.CreateClaimAsync(
            "Kasa ödemesi", Today, [OfficeLine()], ExpensePaymentMethod.CompanyCash);

        await _service.SubmitAsync(claim.Id);
        await _service.ApproveAsync(claim.Id);

        var result = await _service.PayAsync(claim.Id);

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Does.Contain("geri ödeme yapılmaz"));
    }

    [Test]
    public async Task Personele_geri_odeme_borcu_kapatir()
    {
        var claim = await _service.CreateClaimAsync("Mayıs", Today, [OfficeLine()]);
        await _service.SubmitAsync(claim.Id);
        await _service.ApproveAsync(claim.Id);
        _ledger.Entries.Clear();

        var result = await _service.PayAsync(claim.Id, ChartOfAccounts.Bank);
        var entry = _ledger.Entries.Single();
        var reloaded = await _db.ExpenseClaims.SingleAsync(c => c.Id == claim.Id);

        Assert.That(result.Success, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.EmployeePayables));
            Assert.That(entry.CreditAccountCode, Is.EqualTo(ChartOfAccounts.Bank));
            Assert.That(entry.Amount, Is.EqualTo(1_200_00));
            Assert.That(reloaded.Status, Is.EqualTo(ExpenseClaimStatus.Settled));
        });
    }

    [Test]
    public async Task Ayni_fis_iki_kez_odenemez()
    {
        var claim = await _service.CreateClaimAsync("Mayıs", Today, [OfficeLine()]);
        await _service.SubmitAsync(claim.Id);
        await _service.ApproveAsync(claim.Id);
        await _service.PayAsync(claim.Id);
        _ledger.Entries.Clear();

        var second = await _service.PayAsync(claim.Id);

        Assert.That(second.Success, Is.False);
        Assert.That(_ledger.Entries, Is.Empty);
    }

    [Test]
    public async Task Red_muhasebe_kaydi_dogurmaz()
    {
        var claim = await _service.CreateClaimAsync("Mayıs", Today, [OfficeLine()]);
        await _service.SubmitAsync(claim.Id);

        var result = await _service.RejectAsync(claim.Id, "Belge eksik");

        Assert.That(result.Success, Is.True);
        Assert.That(_ledger.Entries, Is.Empty);
    }

    // ── Avans ───────────────────────────────────────────────────────────────────

    [Test]
    public async Task Avans_gider_degil_alacak_olarak_yazilir()
    {
        await _service.IssueAdvanceAsync("Ahmet Yılmaz", 5_000_00, Today);

        var entry = _ledger.Entries.Single();

        Assert.Multiple(() =>
        {
            Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.EmployeeAdvances));
            Assert.That(entry.CreditAccountCode, Is.EqualTo(ChartOfAccounts.Cash));
            Assert.That(entry.Amount, Is.EqualTo(5_000_00));
        });
    }

    [Test]
    public async Task Avanstan_mahsup_avansi_dusurur_ve_giderlestirir()
    {
        var advance = await _service.IssueAdvanceAsync("Ahmet Yılmaz", 5_000_00, Today);
        _ledger.Entries.Clear();

        var claim = await _service.CreateClaimAsync(
            "Yol masrafı", Today,
            [new ExpenseLineInput(ExpenseCategory.Travel, "Konaklama", Today, 1_000_00, 0.10m)],
            ExpensePaymentMethod.FromAdvance, cashAdvanceId: advance.Id);

        await _service.SubmitAsync(claim.Id);
        await _service.ApproveAsync(claim.Id);

        var reloadedAdvance = await _db.CashAdvances.SingleAsync(a => a.Id == advance.Id);
        var reloadedClaim = await _db.ExpenseClaims.SingleAsync(c => c.Id == claim.Id);

        Assert.Multiple(() =>
        {
            Assert.That(reloadedAdvance.SettledAmount, Is.EqualTo(1_100_00));
            Assert.That(reloadedAdvance.Outstanding, Is.EqualTo(3_900_00));
            Assert.That(reloadedClaim.Status, Is.EqualTo(ExpenseClaimStatus.Settled));
            Assert.That(_ledger.For(ChartOfAccounts.ServiceCost)!.CreditAccountCode,
                Is.EqualTo(ChartOfAccounts.EmployeeAdvances));
        });
    }

    [Test]
    public async Task Avansi_asan_masraf_onaylanmaz()
    {
        var advance = await _service.IssueAdvanceAsync("Ahmet Yılmaz", 1_000_00, Today);
        _ledger.Entries.Clear();

        var claim = await _service.CreateClaimAsync(
            "Yol masrafı", Today,
            [new ExpenseLineInput(ExpenseCategory.Travel, "Konaklama", Today, 2_000_00, 0m)],
            ExpensePaymentMethod.FromAdvance, cashAdvanceId: advance.Id);

        await _service.SubmitAsync(claim.Id);
        var result = await _service.ApproveAsync(claim.Id);

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Does.Contain("mahsup edilemez"));
        Assert.That(_ledger.Entries, Is.Empty, "reddedilen mahsup deftere yazılmamalı");
    }

    [Test]
    public async Task Avans_iadesi_kasayi_borclandirir()
    {
        var advance = await _service.IssueAdvanceAsync("Ahmet Yılmaz", 5_000_00, Today);
        _ledger.Entries.Clear();

        var result = await _service.RefundAdvanceAsync(advance.Id, 2_000_00);
        var entry = _ledger.Entries.Single();
        var reloaded = await _db.CashAdvances.SingleAsync(a => a.Id == advance.Id);

        Assert.That(result.Success, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(entry.DebitAccountCode, Is.EqualTo(ChartOfAccounts.Cash));
            Assert.That(entry.CreditAccountCode, Is.EqualTo(ChartOfAccounts.EmployeeAdvances));
            Assert.That(reloaded.Outstanding, Is.EqualTo(3_000_00));
        });
    }

    [Test]
    public async Task Kalandan_fazla_iade_reddedilir()
    {
        var advance = await _service.IssueAdvanceAsync("Ahmet Yılmaz", 1_000_00, Today);
        _ledger.Entries.Clear();

        var result = await _service.RefundAdvanceAsync(advance.Id, 2_000_00);

        Assert.That(result.Success, Is.False);
        Assert.That(_ledger.Entries, Is.Empty);
    }

    [Test]
    public async Task Avans_numarasi_ayri_seri_kullanir()
    {
        var advance = await _service.IssueAdvanceAsync("Ahmet", 1_000_00, Today);

        Assert.That(advance.Number, Is.EqualTo("AVN-2026-0001"));
    }
}
