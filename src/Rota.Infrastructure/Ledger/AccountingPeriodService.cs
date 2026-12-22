using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Dönem kilidi ve yıl sonu kapanışı.
///
/// <para><b>Kapanış neden çok satır:</b> yevmiye kaydı tek borç–tek alacaktır. Tekdüzen'in
/// kapanış fişi ise çok bacaklıdır. Bunu tek fişe sığdırmak yerine her sonuç hesabı için
/// ayrı bir devir satırı yazılıyor: aynı <c>TransactionId</c>'yi paylaşırlar, hepsi
/// <see cref="JournalEntryType.Closing"/> tipindedir ve defter-i kebirde hangi hesabın
/// ne kadarla kapandığı tek tek okunur — çok bacaklı tek fişten daha izlenebilir.</para>
/// </summary>
public sealed class AccountingPeriodService(
    IApplicationDbContext db,
    ILedgerService ledger,
    IDateTime dateTime,
    ICurrentUserAccessor currentUser) : IAccountingPeriodService
{
    public async Task<bool> IsOpenAsync(DateOnly date, CancellationToken ct = default)
    {
        var period = await db.AccountingPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Year == date.Year && p.Month == date.Month, ct);

        return period?.AcceptsEntries ?? true;
    }

    public async Task<IReadOnlyList<AccountingPeriod>> GetYearAsync(int year, CancellationToken ct = default)
    {
        var existing = await db.AccountingPeriods
            .Where(p => p.Year == year)
            .OrderBy(p => p.Month)
            .ToListAsync(ct);

        // Kaydı olmayan ay açıktır; ekranın 12 satırı da göstermesi için geçici nesne üretilir
        // (veritabanına yazılmaz — boş satırlarla tablo şişirmenin anlamı yok).
        var result = new List<AccountingPeriod>(12);
        for (var month = 1; month <= 12; month++)
            result.Add(existing.FirstOrDefault(p => p.Month == month) ?? AccountingPeriod.Create(year, month));

        return result;
    }

    public async Task<PeriodResult> CloseAsync(
        int year, int month, bool hardLock = false, string? notes = null, CancellationToken ct = default)
    {
        try { AccountingPeriod.Validate(year, month); }
        catch (ArgumentOutOfRangeException ex) { return PeriodResult.Fail(ex.Message); }

        var period = await GetOrCreateAsync(year, month, ct);

        if (period.Status == PeriodStatus.Locked && !hardLock)
            return PeriodResult.Fail($"{period.Label} kilitli; yeniden kapatılamaz.");

        var by = currentUser.UserId?.ToString();

        if (hardLock) period.Lock(dateTime.Now, by, notes);
        else period.Close(dateTime.Now, by, notes);

        await db.SaveChangesAsync(ct);
        return PeriodResult.Ok;
    }

    public async Task<PeriodResult> ReopenAsync(
        int year, int month, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return PeriodResult.Fail("Yeniden açma gerekçesi zorunludur.");

        var period = await db.AccountingPeriods
            .FirstOrDefaultAsync(p => p.Year == year && p.Month == month, ct);

        if (period is null) return PeriodResult.Ok; // Kaydı yoksa zaten açık.

        try { period.Reopen(dateTime.Now, currentUser.UserId?.ToString(), reason); }
        catch (InvalidOperationException ex) { return PeriodResult.Fail(ex.Message); }

        await db.SaveChangesAsync(ct);
        return PeriodResult.Ok;
    }

    private async Task<AccountingPeriod> GetOrCreateAsync(int year, int month, CancellationToken ct)
    {
        var period = await db.AccountingPeriods
            .FirstOrDefaultAsync(p => p.Year == year && p.Month == month, ct);

        if (period is not null) return period;

        period = AccountingPeriod.Create(year, month);
        period.CompanyId = currentUser.CompanyId ?? Guid.Empty;
        db.AccountingPeriods.Add(period);
        return period;
    }

    // ── Yıl sonu kapanışı ────────────────────────────────────────────────────

    public async Task<YearEndCloseResult> RunYearEndCloseAsync(
        int year, long taxProvision = 0, bool post = true, CancellationToken ct = default)
    {
        if (taxProvision < 0)
            return YearEndCloseResult.Fail(year, "Vergi karşılığı negatif olamaz.");

        var alreadyClosed = await db.LedgerJournals
            .AnyAsync(j => j.Type == JournalEntryType.Closing && j.EntryDate.Year == year, ct);

        if (alreadyClosed)
            return YearEndCloseResult.Fail(year, $"{year} yılı zaten kapatılmış; kapanış fişleri mevcut.");

        var closeDate = new DateOnly(year, 12, 31);

        // Sonuç hesaplarının yıl içi bakiyeleri. Kapanış devirleri hariç tutulur — henüz
        // yazılmadıkları için bu koşuda fark etmez, ama önizlemenin ikinci kez alınması
        // hâlinde bakiyeleri sıfırlanmış göstermemesi için kural burada da uygulanıyor.
        var balances = await ResultAccountBalancesAsync(year, ct);

        var lines = new List<ClosingLine>();

        foreach (var (code, name, type, balance) in balances.OrderBy(b => b.Code))
        {
            if (balance == 0) continue;

            // Bakiye normal yönündeyse hesap ters taraftan kapatılır. Ters bakiyeli hesap
            // (611 Satış İskontoları gibi gelir grubunda borç bakiyeli çalışan (-) hesaplar)
            // kendi yönünden kapanır; işaret çevrimini burada tek yerde yapıyoruz.
            var normalIsCredit = type == AccountType.Revenue;
            var closeOnDebitSide = balance > 0 == normalIsCredit;
            var amount = Math.Abs(balance);

            lines.Add(closeOnDebitSide
                ? new ClosingLine(code, ChartOfAccounts.ProfitAndLoss, amount, $"{name} kapanışı")
                : new ClosingLine(ChartOfAccounts.ProfitAndLoss, code, amount, $"{name} kapanışı"));
        }

        var revenue = balances.Where(b => b.Type == AccountType.Revenue).Sum(b => b.Balance);
        var expense = balances.Where(b => b.Type == AccountType.Expense).Sum(b => b.Balance);
        var grossProfit = revenue - expense;

        if (grossProfit > 0)
        {
            if (taxProvision > grossProfit)
                return YearEndCloseResult.Fail(year, "Vergi karşılığı dönem kârını aşamaz.");

            // 690 → 692 (brüt kâr), 691 → 370 (karşılık), 692 → 691 (karşılığın kapatılması)
            lines.Add(new ClosingLine(
                ChartOfAccounts.ProfitAndLoss, ChartOfAccounts.NetProfitOrLoss, grossProfit,
                $"{year} dönem kârının devri"));

            if (taxProvision > 0)
            {
                lines.Add(new ClosingLine(
                    ChartOfAccounts.TaxProvision, ChartOfAccounts.TaxProvisionPayable, taxProvision,
                    $"{year} vergi ve yasal yükümlülük karşılığı"));

                lines.Add(new ClosingLine(
                    ChartOfAccounts.NetProfitOrLoss, ChartOfAccounts.TaxProvision, taxProvision,
                    "Vergi karşılığının 692'ye devri"));
            }

            var net = grossProfit - taxProvision;
            if (net > 0)
                lines.Add(new ClosingLine(
                    ChartOfAccounts.NetProfitOrLoss, ChartOfAccounts.NetProfitForPeriod, net,
                    $"{year} dönem net kârının özkaynağa devri"));

            return await FinishAsync(year, post, grossProfit, taxProvision, net, lines, closeDate, ct);
        }

        if (grossProfit < 0)
        {
            var loss = -grossProfit;

            // Zararda vergi karşılığı ayrılmaz; 692 borç bakiyeli kalır ve 591'e devredilir.
            lines.Add(new ClosingLine(
                ChartOfAccounts.NetProfitOrLoss, ChartOfAccounts.ProfitAndLoss, loss,
                $"{year} dönem zararının devri"));

            lines.Add(new ClosingLine(
                ChartOfAccounts.NetLossForPeriod, ChartOfAccounts.NetProfitOrLoss, loss,
                $"{year} dönem net zararının özkaynağa devri"));

            return await FinishAsync(year, post, grossProfit, 0, grossProfit, lines, closeDate, ct);
        }

        // Kâr da zarar da yok: sonuç hesapları varsa yine 690'a devredilir, 690 sıfırla kapanır.
        return await FinishAsync(year, post, 0, 0, 0, lines, closeDate, ct);
    }

    public async Task<PeriodResult> TransferToRetainedEarningsAsync(
        int year, bool post = true, CancellationToken ct = default)
    {
        var closed = await db.LedgerJournals
            .AnyAsync(j => j.Type == JournalEntryType.Closing && j.EntryDate.Year == year, ct);

        if (!closed) return PeriodResult.Fail($"{year} yılı kapatılmadan devir yapılamaz.");

        var profit = await AccountBalanceAsync(ChartOfAccounts.NetProfitForPeriod, year, ct);
        var loss = await AccountBalanceAsync(ChartOfAccounts.NetLossForPeriod, year, ct);

        if (profit == 0 && loss == 0)
            return PeriodResult.Fail("Devredilecek dönem sonucu bulunamadı; devir zaten yapılmış olabilir.");

        // 590 alacak bakiyelidir (kâr), 591 borç bakiyeli (-) hesaptır. Her ikisi de kendi
        // ters yönünden kapatılıp geçmiş yıllar hesabına aktarılır.
        var transferDate = new DateOnly(year + 1, 1, 1);
        var transactionId = Guid.NewGuid();

        if (profit != 0)
            await PostAsync(new ClosingLine(
                ChartOfAccounts.NetProfitForPeriod, ChartOfAccounts.RetainedEarnings, Math.Abs(profit),
                $"{year} dönem kârının geçmiş yıllara devri"), transferDate, transactionId, post, ct);

        if (loss != 0)
            await PostAsync(new ClosingLine(
                ChartOfAccounts.AccumulatedLosses, ChartOfAccounts.NetLossForPeriod, Math.Abs(loss),
                $"{year} dönem zararının geçmiş yıllara devri"), transferDate, transactionId, post, ct);

        if (post) await db.SaveChangesAsync(ct);
        return PeriodResult.Ok;
    }

    // ── Yardımcılar ──────────────────────────────────────────────────────────

    private async Task<YearEndCloseResult> FinishAsync(
        int year, bool post, long grossProfit, long taxProvision, long netProfit,
        List<ClosingLine> lines, DateOnly closeDate, CancellationToken ct)
    {
        if (!post)
            return new YearEndCloseResult(year, false, grossProfit, taxProvision, netProfit, lines);

        var transactionId = Guid.NewGuid();

        foreach (var line in lines)
            await PostAsync(line, closeDate, transactionId, post: true, ct);

        // Kapanış yazıldıktan sonra yılın 12 ayı kilitlenir: kapanmış bir yıla kayıt atmak
        // kapanış fişlerini geçersiz kılar ve bilançoyu sessizce dengesizleştirir.
        for (var month = 1; month <= 12; month++)
        {
            var period = await GetOrCreateAsync(year, month, ct);
            period.Lock(dateTime.Now, currentUser.UserId?.ToString(), $"{year} yıl sonu kapanışı");
        }

        await db.SaveChangesAsync(ct);
        return new YearEndCloseResult(year, true, grossProfit, taxProvision, netProfit, lines);
    }

    private async Task PostAsync(
        ClosingLine line, DateOnly date, Guid transactionId, bool post, CancellationToken ct)
    {
        if (!post) return;

        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            line.DebitAccountCode, line.CreditAccountCode, line.Amount, line.Description,
            JournalEntryType.Closing, date, Reference: $"KAPANIS-{date.Year}",
            TransactionId: transactionId), ct);
    }

    /// <summary>Bir yılın sonuç hesabı bakiyeleri (kapanış devirleri hariç, normal yönde).</summary>
    private async Task<List<(string Code, string Name, AccountType Type, long Balance)>>
        ResultAccountBalancesAsync(int year, CancellationToken ct)
    {
        var accounts = await db.LedgerAccounts.AsNoTracking()
            .Where(a => a.Type == AccountType.Revenue || a.Type == AccountType.Expense)
            .Select(a => new { a.Id, a.Code, a.Name, a.Type })
            .ToListAsync(ct);

        var ids = accounts.Select(a => a.Id).ToList();

        var movements = await db.LedgerJournals.AsNoTracking()
            .Where(j => j.EntryDate.Year == year && j.Type != JournalEntryType.Closing)
            .Where(j => ids.Contains(j.DebitAccountId) || ids.Contains(j.CreditAccountId))
            .Select(j => new { j.DebitAccountId, j.CreditAccountId, j.BaseAmount })
            .ToListAsync(ct);

        return accounts.Select(a =>
        {
            var debits = movements.Where(m => m.DebitAccountId == a.Id).Sum(m => m.BaseAmount);
            var credits = movements.Where(m => m.CreditAccountId == a.Id).Sum(m => m.BaseAmount);
            var balance = a.Type == AccountType.Expense ? debits - credits : credits - debits;
            return (a.Code, a.Name, a.Type, balance);
        }).ToList();
    }

    /// <summary>Bir hesabın yıl sonu itibarıyla normal yönlü bakiyesi.</summary>
    private async Task<long> AccountBalanceAsync(string code, int year, CancellationToken ct)
    {
        var account = await db.LedgerAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Code == code, ct);

        if (account is null) return 0;

        var limit = new DateOnly(year, 12, 31);

        var debits = await db.LedgerJournals.AsNoTracking()
            .Where(j => j.DebitAccountId == account.Id && j.EntryDate <= limit)
            .SumAsync(j => (long?)j.BaseAmount, ct) ?? 0;

        var credits = await db.LedgerJournals.AsNoTracking()
            .Where(j => j.CreditAccountId == account.Id && j.EntryDate <= limit)
            .SumAsync(j => (long?)j.BaseAmount, ct) ?? 0;

        return LedgerAccount.IsDebitNormal(account.Type) ? debits - credits : credits - debits;
    }
}
