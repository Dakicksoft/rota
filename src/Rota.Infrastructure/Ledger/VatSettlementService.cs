using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Ay sonu KDV mahsuplaştırması.
///
/// <para>Akış üç adım ve her adım tek borç–tek alacak:</para>
/// <list type="number">
///   <item>Devreden KDV cari aya alınır: <b>191 borç / 190 alacak</b>.</item>
///   <item>Hesaplanan ile indirilecek karşılaştırılır: <b>391 borç / 191 alacak</b>,
///         küçük olan kadar.</item>
///   <item>Kalan: hesaplanan fazlaysa <b>391 borç / 360 alacak</b> (ödenecek KDV),
///         indirilecek fazlaysa <b>190 borç / 191 alacak</b> (sonraki aya devir).</item>
/// </list>
/// </summary>
public sealed class VatSettlementService(
    IApplicationDbContext db, ILedgerService ledger, IDateTime dateTime) : IVatSettlementService
{
    public async Task<bool> IsSettledAsync(int year, int month, CancellationToken ct = default)
    {
        var reference = Reference(year, month);

        return await db.LedgerJournals.AsNoTracking()
            .AnyAsync(j => j.Type == JournalEntryType.VatSettlement && j.Reference == reference, ct);
    }

    public async Task<VatSettlementResult> SettleAsync(
        int year, int month, bool post = true, CancellationToken ct = default)
    {
        try { AccountingPeriod.Validate(year, month); }
        catch (ArgumentOutOfRangeException ex)
        {
            return VatSettlementResult.Fail(year, month, ex.Message);
        }

        if (post && await IsSettledAsync(year, month, ct))
            return VatSettlementResult.Fail(year, month,
                $"{AccountingPeriod.MonthName(month)} {year} dönemi zaten mahsuplaştırılmış.");

        var periodEnd = new DateOnly(year, month, DateTime.DaysInMonth(year, month));

        // Ay içi hareketler: mahsup fişlerinin kendisi hariç, yoksa ikinci koşu kendi
        // yazdığı kaydı ay içi hareket sanar.
        var calculated = await MovementAsync(ChartOfAccounts.CalculatedVat, year, month, ct);
        var deductible = await MovementAsync(ChartOfAccounts.DeductibleVat, year, month, ct);

        // Devreden KDV bir bakiyedir, ay içi hareket değil: önceki dönemlerden kalan.
        var carriedIn = await BalanceAsync(ChartOfAccounts.CarriedForwardVat, periodEnd, ct);

        var totalDeductible = deductible + carriedIn;
        var payable = Math.Max(0, calculated - totalDeductible);
        var carriedForward = Math.Max(0, totalDeductible - calculated);

        if (!post)
            return new VatSettlementResult(
                year, month, false, calculated, deductible, carriedIn, payable, carriedForward);

        if (calculated == 0 && totalDeductible == 0)
            return new VatSettlementResult(year, month, true, 0, 0, 0, 0, 0);

        var reference = Reference(year, month);
        var description = $"KDV mahsubu {month:00}.{year}";

        // 1) Devreden KDV cari ayın indirilecek KDV'sine katılır.
        if (carriedIn > 0)
            await PostAsync(ChartOfAccounts.DeductibleVat, ChartOfAccounts.CarriedForwardVat,
                carriedIn, $"{description} — devreden KDV mahsubu", periodEnd, reference, ct);

        // 2) Karşılıklı kapatma: küçük olan kadar.
        var offset = Math.Min(calculated, totalDeductible);
        if (offset > 0)
            await PostAsync(ChartOfAccounts.CalculatedVat, ChartOfAccounts.DeductibleVat,
                offset, description, periodEnd, reference, ct);

        // 3) Kalan: ya devlete borç, ya sonraki aya devir.
        if (payable > 0)
            await PostAsync(ChartOfAccounts.CalculatedVat, ChartOfAccounts.TaxesPayable,
                payable, $"{description} — ödenecek KDV", periodEnd, reference, ct);

        if (carriedForward > 0)
            await PostAsync(ChartOfAccounts.CarriedForwardVat, ChartOfAccounts.DeductibleVat,
                carriedForward, $"{description} — sonraki aya devir", periodEnd, reference, ct);

        await db.SaveChangesAsync(ct);

        return new VatSettlementResult(
            year, month, true, calculated, deductible, carriedIn, payable, carriedForward);
    }

    private Task PostAsync(
        string debit, string credit, long amount, string description,
        DateOnly date, string reference, CancellationToken ct) =>
        ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            debit, credit, amount, description, JournalEntryType.VatSettlement,
            date, "TRY", reference), ct);

    /// <summary>Bir hesabın ay içi net hareketi (normal yönde). Mahsup fişleri sayılmaz.</summary>
    private async Task<long> MovementAsync(
        string code, int year, int month, CancellationToken ct)
    {
        var account = await db.LedgerAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Code == code, ct);

        if (account is null) return 0;

        var movements = await db.LedgerJournals.AsNoTracking()
            .Where(j => j.EntryDate.Year == year && j.EntryDate.Month == month
                        && j.Type != JournalEntryType.VatSettlement
                        && (j.DebitAccountId == account.Id || j.CreditAccountId == account.Id))
            .Select(j => new { j.DebitAccountId, j.BaseAmount })
            .ToListAsync(ct);

        var debits = movements.Where(m => m.DebitAccountId == account.Id).Sum(m => m.BaseAmount);
        var credits = movements.Sum(m => m.BaseAmount) - debits;

        return LedgerAccount.IsDebitNormal(account.Type) ? debits - credits : credits - debits;
    }

    /// <summary>Bir hesabın verilen tarihe kadarki bakiyesi (normal yönde).</summary>
    private async Task<long> BalanceAsync(string code, DateOnly asOf, CancellationToken ct)
    {
        var account = await db.LedgerAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Code == code, ct);

        if (account is null) return 0;

        var debits = await db.LedgerJournals.AsNoTracking()
            .Where(j => j.DebitAccountId == account.Id && j.EntryDate <= asOf)
            .SumAsync(j => (long?)j.BaseAmount, ct) ?? 0;

        var credits = await db.LedgerJournals.AsNoTracking()
            .Where(j => j.CreditAccountId == account.Id && j.EntryDate <= asOf)
            .SumAsync(j => (long?)j.BaseAmount, ct) ?? 0;

        return LedgerAccount.IsDebitNormal(account.Type) ? debits - credits : credits - debits;
    }

    private static string Reference(int year, int month) => $"KDV-{year}{month:00}";
}
