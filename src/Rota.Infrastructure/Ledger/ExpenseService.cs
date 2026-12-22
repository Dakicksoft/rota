using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Masraf fişi ve avansın muhasebe tarafı. Her durum değişikliği tek bir işlem sınırında
/// hem durumu hem yevmiye kaydını kalıcılaştırır.
/// </summary>
public sealed class ExpenseService(
    IApplicationDbContext db,
    ILedgerService ledger,
    ICurrentUserAccessor currentUser,
    INumberSequenceService numbers,
    IDateTime dateTime) : IExpenseService
{
    private const string ClaimSource = "expense-claim";
    private const string AdvanceSource = "cash-advance";

    public async Task<ExpenseClaim> CreateClaimAsync(
        string title, DateOnly claimDate, IReadOnlyList<ExpenseLineInput> lines,
        ExpensePaymentMethod paymentMethod = ExpensePaymentMethod.Reimbursable,
        Guid? driverId = null, Guid? vehicleId = null, Guid? cashAdvanceId = null,
        string? notes = null, CancellationToken ct = default)
    {
        var claim = ExpenseClaim.Create(
            await NextNumberAsync("MSR", claimDate, ct), title, claimDate, paymentMethod,
            currentUser.UserId, driverId, vehicleId, cashAdvanceId, notes: notes);

        db.ExpenseClaims.Add(claim);

        var records = lines.Select((line, index) => ExpenseClaimLine.Create(
            claim.Id, line.Category, line.Description, line.IncurredOn, line.NetAmount,
            line.VatRate, line.DocumentKind, line.DocumentNo, line.SupplierName,
            line.SupplierTaxNumber, line.VatDeductible, line.ReceiptFileId, index)).ToList();

        db.ExpenseClaimLines.AddRange(records);
        claim.Recalculate(records);

        await db.SaveChangesAsync(ct);
        return claim;
    }

    public async Task<ExpenseResult> SubmitAsync(Guid claimId, CancellationToken ct = default)
    {
        var claim = await FindClaimAsync(claimId, ct);
        if (claim is null) return ExpenseResult.Fail("Masraf fişi bulunamadı.");

        if (!claim.Submit(dateTime.Now))
            return ExpenseResult.Fail(claim.Total <= 0
                ? "Tutarsız fiş onaya gönderilemez."
                : $"'{ExpenseClaim.Label(claim.Status)}' durumundaki fiş onaya gönderilemez.");

        await db.SaveChangesAsync(ct);
        return ExpenseResult.Ok;
    }

    public async Task<ExpenseResult> ApproveAsync(Guid claimId, CancellationToken ct = default)
    {
        var claim = await FindClaimAsync(claimId, ct);
        if (claim is null) return ExpenseResult.Fail("Masraf fişi bulunamadı.");

        if (!claim.Approve(currentUser.UserId ?? Guid.Empty, dateTime.Now))
            return ExpenseResult.Fail($"'{ExpenseClaim.Label(claim.Status)}' durumundaki fiş onaylanamaz.");

        var lines = await db.ExpenseClaimLines.Where(l => l.ClaimId == claim.Id).ToListAsync(ct);

        // Avanstan mahsupta önce avansın yettiğinden emin olunur; yetmiyorsa onay geri alınır.
        CashAdvance? advance = null;

        if (claim.PaymentMethod == ExpensePaymentMethod.FromAdvance)
        {
            advance = await db.CashAdvances.FirstOrDefaultAsync(a => a.Id == claim.CashAdvanceId, ct);
            if (advance is null) return ExpenseResult.Fail("Mahsup edilecek avans bulunamadı.");

            if (!advance.Settle(claim.Total, dateTime.Now))
                return ExpenseResult.Fail(
                    $"Avansın kalanı {advance.Outstanding / 100m:N2} ₺; "
                    + $"{claim.Total / 100m:N2} ₺ mahsup edilemez.");
        }

        await PostClaimAsync(claim, lines, ct);
        claim.MarkPosted();

        // Şirket ödemişse ya da avanstan düşülmüşse borç doğmaz; fiş burada kapanır.
        if (!claim.RequiresPayout) claim.Settle(dateTime.Now);

        await db.SaveChangesAsync(ct);
        return ExpenseResult.Ok;
    }

    public async Task<ExpenseResult> RejectAsync(
        Guid claimId, string reason, CancellationToken ct = default)
    {
        var claim = await FindClaimAsync(claimId, ct);
        if (claim is null) return ExpenseResult.Fail("Masraf fişi bulunamadı.");

        if (!claim.Reject(reason, dateTime.Now))
            return ExpenseResult.Fail($"'{ExpenseClaim.Label(claim.Status)}' durumundaki fiş reddedilemez.");

        await db.SaveChangesAsync(ct);
        return ExpenseResult.Ok;
    }

    public async Task<ExpenseResult> PayAsync(
        Guid claimId, string cashAccountCode = ChartOfAccounts.Bank, CancellationToken ct = default)
    {
        var claim = await FindClaimAsync(claimId, ct);
        if (claim is null) return ExpenseResult.Fail("Masraf fişi bulunamadı.");

        if (!claim.RequiresPayout)
            return ExpenseResult.Fail(
                $"'{ExpenseClaim.Label(claim.PaymentMethod)}' fişinde geri ödeme yapılmaz.");

        if (!claim.Settle(dateTime.Now))
            return ExpenseResult.Fail($"'{ExpenseClaim.Label(claim.Status)}' durumundaki fiş ödenemez.");

        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.EmployeePayables, cashAccountCode, claim.Total,
            $"Masraf fişi {claim.Number} geri ödemesi", JournalEntryType.General,
            DateOnly.FromDateTime(dateTime.Now), claim.Currency, claim.Number,
            claim.Id, ClaimSource), ct);

        await db.SaveChangesAsync(ct);
        return ExpenseResult.Ok;
    }

    public async Task<CashAdvance> IssueAdvanceAsync(
        string holderName, long amount, DateOnly issuedOn, Guid? driverId = null,
        Guid? manifestId = null, string? sourceAccountCode = null, string? notes = null,
        CancellationToken ct = default)
    {
        var advance = CashAdvance.Create(
            await NextNumberAsync("AVN", issuedOn, ct), holderName, amount, issuedOn,
            driverId, currentUser.UserId, manifestId, sourceAccountCode, notes: notes);

        db.CashAdvances.Add(advance);

        // Avans gider değildir: para personele geçti ama hâlâ şirketin alacağı.
        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.EmployeeAdvances, advance.SourceAccountCode, amount,
            $"Avans {advance.Number} — {advance.HolderName}", JournalEntryType.General,
            issuedOn, advance.Currency, advance.Number, advance.Id, AdvanceSource), ct);

        await db.SaveChangesAsync(ct);
        return advance;
    }

    public async Task<ExpenseResult> RefundAdvanceAsync(
        Guid advanceId, long amount, string cashAccountCode = ChartOfAccounts.Cash,
        CancellationToken ct = default)
    {
        var advance = await db.CashAdvances.FirstOrDefaultAsync(a => a.Id == advanceId, ct);
        if (advance is null) return ExpenseResult.Fail("Avans bulunamadı.");

        if (!advance.Refund(amount, dateTime.Now))
            return ExpenseResult.Fail($"Avansın kalanı {advance.Outstanding / 100m:N2} ₺.");

        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            cashAccountCode, ChartOfAccounts.EmployeeAdvances, amount,
            $"Avans {advance.Number} iadesi", JournalEntryType.General,
            DateOnly.FromDateTime(dateTime.Now), advance.Currency, advance.Number,
            advance.Id, AdvanceSource), ct);

        await db.SaveChangesAsync(ct);
        return ExpenseResult.Ok;
    }

    /// <summary>
    /// Giderleştirme. Gider hesapları kalem türüne göre ayrışır (740/760/770/780);
    /// indirilebilir KDV 191'e, indirilemeyen KDV gidere eklenir — indirilemeyen KDV
    /// varlık değil maliyettir.
    /// </summary>
    private async Task PostClaimAsync(
        ExpenseClaim claim, IReadOnlyList<ExpenseClaimLine> lines, CancellationToken ct)
    {
        var byAccount = lines
            .GroupBy(l => l.LedgerAccountCode)
            .Select(g => new
            {
                Account = g.Key,
                Amount = g.Sum(l => l.NetAmount) + g.Where(l => !l.IsVatDeductible).Sum(l => l.VatAmount),
            })
            .Where(x => x.Amount > 0);

        foreach (var group in byAccount)
            await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
                group.Account, claim.CounterAccount, group.Amount,
                $"Masraf fişi {claim.Number} — {claim.Title}", JournalEntryType.General,
                claim.ClaimDate, claim.Currency, claim.Number, claim.Id, ClaimSource), ct);

        if (claim.DeductibleVat > 0)
            await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
                ChartOfAccounts.DeductibleVat, claim.CounterAccount, claim.DeductibleVat,
                $"Masraf fişi {claim.Number} — indirilecek KDV", JournalEntryType.General,
                claim.ClaimDate, claim.Currency, claim.Number, claim.Id, ClaimSource), ct);
    }

    private Task<ExpenseClaim?> FindClaimAsync(Guid id, CancellationToken ct) =>
        db.ExpenseClaims.FirstOrDefaultAsync(c => c.Id == id, ct);

    /// <summary>
    /// Belge numarası: <c>MSR-2026-0001</c>. Sayaç yılın kayıt sayısından türetilir;
    /// numara birincil anahtar değil, insan-okunur referanstır.
    /// </summary>
    private async Task<string> NextNumberAsync(string prefix, DateOnly date, CancellationToken ct)
    {
        var advance = prefix == "AVN";

        var sequence = await numbers.NextAsync(
            advance ? NumberSequenceKinds.CashAdvance : NumberSequenceKinds.ExpenseClaim,
            date.Year, ct);

        return advance
            ? DocumentNumbers.CashAdvance(date.Year, sequence)
            : DocumentNumbers.ExpenseClaim(date.Year, sequence);
    }
}
