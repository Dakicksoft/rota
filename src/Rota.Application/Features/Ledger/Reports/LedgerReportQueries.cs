using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Application.Features.Ledger.Reports;

// ── Mizan ────────────────────────────────────────────────────────────────────

public sealed record TrialBalanceRow(
    string Code, string Name, AccountType Type, long Debit, long Credit, long Balance);

/// <summary>Mizan — borç ve alacak toplamları eşit değilse defter bozuktur.</summary>
public sealed record TrialBalanceResult(
    IReadOnlyList<TrialBalanceRow> Rows, long TotalDebit, long TotalCredit, bool IsBalanced,
    DateOnly? From, DateOnly? To);

/// <summary>
/// Mizan raporu. Her hesabın dönem içindeki borç/alacak toplamlarını ve normal-bakiye kuralına göre
/// bakiyesini verir. Çift taraflı kayıt doğru işliyorsa toplam borç = toplam alacaktır.
/// </summary>
public sealed record GetTrialBalanceQuery(DateOnly? From = null, DateOnly? To = null)
    : IRequest<TrialBalanceResult>;

internal sealed class GetTrialBalanceHandler(IApplicationDbContext db)
    : IRequestHandler<GetTrialBalanceQuery, TrialBalanceResult>
{
    public async ValueTask<TrialBalanceResult> Handle(GetTrialBalanceQuery request, CancellationToken cancellationToken)
    {
        var journals = FilterByDate(db.LedgerJournals.AsNoTracking(), request.From, request.To);

        // Hesap başına borç ve alacak toplamları ayrı gruplanır, sonra bellekte birleştirilir —
        // tek sorguda iki yönlü toplama SQL tarafında karmaşıklaşır ve hesap sayısı küçüktür.
        var debits = await journals
            .GroupBy(j => j.DebitAccountId)
            .Select(g => new { AccountId = g.Key, Total = g.Sum(x => x.BaseAmount) })
            .ToListAsync(cancellationToken);

        var credits = await journals
            .GroupBy(j => j.CreditAccountId)
            .Select(g => new { AccountId = g.Key, Total = g.Sum(x => x.BaseAmount) })
            .ToListAsync(cancellationToken);

        var accounts = await db.LedgerAccounts.AsNoTracking()
            .Select(a => new { a.Id, a.Code, a.Name, a.Type })
            .ToListAsync(cancellationToken);

        var debitMap = debits.ToDictionary(d => d.AccountId, d => d.Total);
        var creditMap = credits.ToDictionary(c => c.AccountId, c => c.Total);

        var rows = accounts
            .Select(a =>
            {
                var debit = debitMap.GetValueOrDefault(a.Id);
                var credit = creditMap.GetValueOrDefault(a.Id);
                var balance = LedgerAccount.IsDebitNormal(a.Type) ? debit - credit : credit - debit;
                return new TrialBalanceRow(a.Code, a.Name, a.Type, debit, credit, balance);
            })
            .Where(r => r.Debit != 0 || r.Credit != 0)
            .OrderBy(r => r.Code)
            .ToList();

        var totalDebit = rows.Sum(r => r.Debit);
        var totalCredit = rows.Sum(r => r.Credit);

        return new TrialBalanceResult(
            rows, totalDebit, totalCredit, totalDebit == totalCredit, request.From, request.To);
    }

    internal static IQueryable<LedgerJournal> FilterByDate(
        IQueryable<LedgerJournal> query, DateOnly? from, DateOnly? to)
    {
        if (from is { } f) query = query.Where(j => j.EntryDate >= f);
        if (to is { } t) query = query.Where(j => j.EntryDate <= t);
        return query;
    }
}

// ── Bilanço ──────────────────────────────────────────────────────────────────

public sealed record BalanceSheetLine(string Code, string Name, long Balance);

/// <summary>Bilanço — Aktif = Pasif + Özkaynak (+ dönem net kârı) eşitliği kontrol edilir.</summary>
public sealed record BalanceSheetResult(
    IReadOnlyList<BalanceSheetLine> Assets,
    IReadOnlyList<BalanceSheetLine> Liabilities,
    IReadOnlyList<BalanceSheetLine> Equity,
    long TotalAssets, long TotalLiabilities, long TotalEquity, long NetIncome,
    bool IsBalanced, DateOnly AsOf);

public sealed record GetBalanceSheetQuery(DateOnly? AsOf = null) : IRequest<BalanceSheetResult>;

internal sealed class GetBalanceSheetHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetBalanceSheetQuery, BalanceSheetResult>
{
    public async ValueTask<BalanceSheetResult> Handle(GetBalanceSheetQuery request, CancellationToken cancellationToken)
    {
        var asOf = request.AsOf ?? DateOnly.FromDateTime(dateTime.Now);
        var balances = await AccountBalanceReader.ReadAsync(db, from: null, to: asOf, cancellationToken);

        List<BalanceSheetLine> Section(AccountType type) => balances
            .Where(b => b.Type == type && b.Balance != 0)
            .Select(b => new BalanceSheetLine(b.Code, b.Name, b.Balance))
            .OrderBy(l => l.Code)
            .ToList();

        var assets = Section(AccountType.Asset);
        var liabilities = Section(AccountType.Liability);
        var equity = Section(AccountType.Equity);

        var totalAssets = assets.Sum(a => a.Balance);
        var totalLiabilities = liabilities.Sum(l => l.Balance);
        var totalEquity = equity.Sum(e => e.Balance);

        // Dönem kârı henüz özkaynağa aktarılmadığı için bilanço denkliği ancak gelir−gider
        // farkı eklenerek sağlanır (kapanış kaydı yapılmamış defterin normal hâli).
        var revenue = balances.Where(b => b.Type == AccountType.Revenue).Sum(b => b.Balance);
        var expenses = balances.Where(b => b.Type == AccountType.Expense).Sum(b => b.Balance);
        var netIncome = revenue - expenses;

        return new BalanceSheetResult(
            assets, liabilities, equity, totalAssets, totalLiabilities, totalEquity, netIncome,
            totalAssets == totalLiabilities + totalEquity + netIncome, asOf);
    }
}

// ── Gelir tablosu ────────────────────────────────────────────────────────────

public sealed record IncomeStatementLine(string Code, string Name, long Amount);

public sealed record IncomeStatementResult(
    IReadOnlyList<IncomeStatementLine> Revenues,
    IReadOnlyList<IncomeStatementLine> Expenses,
    long TotalRevenue, long TotalExpense, long NetIncome,
    DateOnly From, DateOnly To);

/// <summary>Gelir tablosu — dönem içi gelir ve giderler; net kâr = gelir − gider.</summary>
public sealed record GetIncomeStatementQuery(DateOnly? From = null, DateOnly? To = null)
    : IRequest<IncomeStatementResult>;

internal sealed class GetIncomeStatementHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetIncomeStatementQuery, IncomeStatementResult>
{
    public async ValueTask<IncomeStatementResult> Handle(GetIncomeStatementQuery request, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(dateTime.Now);
        var from = request.From ?? new DateOnly(today.Year, 1, 1);
        var to = request.To ?? today;

        var balances = await AccountBalanceReader.ReadAsync(
            db, from, to, cancellationToken, excludeClosing: true);

        var revenues = balances
            .Where(b => b.Type == AccountType.Revenue && b.Balance != 0)
            .Select(b => new IncomeStatementLine(b.Code, b.Name, b.Balance))
            .OrderBy(l => l.Code).ToList();

        var expenses = balances
            .Where(b => b.Type == AccountType.Expense && b.Balance != 0)
            .Select(b => new IncomeStatementLine(b.Code, b.Name, b.Balance))
            .OrderBy(l => l.Code).ToList();

        var totalRevenue = revenues.Sum(r => r.Amount);
        var totalExpense = expenses.Sum(e => e.Amount);

        return new IncomeStatementResult(
            revenues, expenses, totalRevenue, totalExpense, totalRevenue - totalExpense, from, to);
    }
}

// ── Defter-i kebir ───────────────────────────────────────────────────────────

/// <summary>
/// Defter-i kebir satırı. Borç/alacak ve yürüyen bakiye <b>yerel para karşılığıdır</b>;
/// dövizli kayıtta işlemin kendi tutarı <paramref name="OriginalAmount"/> ve
/// <paramref name="Currency"/> ile bilgi amaçlı taşınır.
/// </summary>
public sealed record GeneralLedgerEntry(
    DateOnly EntryDate, string Number, string? Description, string? Reference,
    long Debit, long Credit, long RunningBalance,
    long? OriginalAmount = null, string? Currency = null);

public sealed record GeneralLedgerResult(
    string AccountCode, string AccountName, AccountType Type,
    long OpeningBalance, long ClosingBalance, IReadOnlyList<GeneralLedgerEntry> Entries);

/// <summary>Bir hesabın hareket dökümü ve yürüyen bakiyesi.</summary>
public sealed record GetGeneralLedgerQuery(string AccountCode, DateOnly? From = null, DateOnly? To = null)
    : IRequest<GeneralLedgerResult?>;

internal sealed class GetGeneralLedgerHandler(IApplicationDbContext db)
    : IRequestHandler<GetGeneralLedgerQuery, GeneralLedgerResult?>
{
    public async ValueTask<GeneralLedgerResult?> Handle(GetGeneralLedgerQuery request, CancellationToken cancellationToken)
    {
        var account = await db.LedgerAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Code == request.AccountCode, cancellationToken);
        if (account is null) return null;

        var debitNormal = LedgerAccount.IsDebitNormal(account.Type);

        // Açılış bakiyesi: dönem başından önceki tüm hareketler.
        long opening = 0;
        if (request.From is { } from)
        {
            var priorDebits = await db.LedgerJournals.AsNoTracking()
                .Where(j => j.DebitAccountId == account.Id && j.EntryDate < from)
                .SumAsync(j => (long?)j.BaseAmount, cancellationToken) ?? 0;
            var priorCredits = await db.LedgerJournals.AsNoTracking()
                .Where(j => j.CreditAccountId == account.Id && j.EntryDate < from)
                .SumAsync(j => (long?)j.BaseAmount, cancellationToken) ?? 0;
            opening = debitNormal ? priorDebits - priorCredits : priorCredits - priorDebits;
        }

        var query = GetTrialBalanceHandler.FilterByDate(
            db.LedgerJournals.AsNoTracking()
                .Where(j => j.DebitAccountId == account.Id || j.CreditAccountId == account.Id),
            request.From, request.To);

        var rows = await query
            .OrderBy(j => j.EntryDate).ThenBy(j => j.Created)
            .Select(j => new
            {
                j.EntryDate, j.Number, j.Description, j.Reference,
                j.Amount, j.BaseAmount, j.Currency,
                IsDebit = j.DebitAccountId == account.Id,
            })
            .ToListAsync(cancellationToken);

        var running = opening;
        var entries = new List<GeneralLedgerEntry>(rows.Count);
        foreach (var r in rows)
        {
            // Yürüyen bakiye daima yerel para karşılığından: 1.000 USD ile 1.000 TL
            // aynı kolonda toplanırsa defter anlamını yitirir.
            running += (r.IsDebit == debitNormal) ? r.BaseAmount : -r.BaseAmount;
            // Dövizli kayıtta orijinal tutar ayrı taşınır; kolonlar TL karşılığıyla toplanır.
            var isForeign = r.Currency != ExchangeRate.BaseCurrency;

            entries.Add(new GeneralLedgerEntry(
                r.EntryDate, r.Number, r.Description, r.Reference,
                r.IsDebit ? r.BaseAmount : 0, r.IsDebit ? 0 : r.BaseAmount, running,
                isForeign ? r.Amount : null, isForeign ? r.Currency : null));
        }

        return new GeneralLedgerResult(account.Code, account.Name, account.Type, opening, running, entries);
    }
}

// ── Alacak yaşlandırma ───────────────────────────────────────────────────────

public sealed record ArAgingBucket(string Label, int InvoiceCount, long Amount);

public sealed record ArAgingResult(
    IReadOnlyList<ArAgingBucket> Buckets, long TotalOutstanding, int TotalInvoices, DateOnly AsOf);

/// <summary>Alacak yaşlandırma — tahsil edilmemiş fatura bakiyelerinin vade yaşına göre dağılımı.</summary>
public sealed record GetArAgingQuery(DateOnly? AsOf = null) : IRequest<ArAgingResult>;

internal sealed class GetArAgingHandler(
    IApplicationDbContext db, IExchangeRateService exchangeRates, IDateTime dateTime)
    : IRequestHandler<GetArAgingQuery, ArAgingResult>
{
    public async ValueTask<ArAgingResult> Handle(GetArAgingQuery request, CancellationToken cancellationToken)
    {
        var asOf = request.AsOf ?? DateOnly.FromDateTime(dateTime.Now);

        // Yalnızca gerçekten tahsil bekleyen faturalar: taslak, iptal ve tahsil edilmişler dışarıda.
        var open = await db.LedgerInvoices.AsNoTracking()
            .Where(i => i.Balance > 0
                        && i.Status != InvoiceStatus.Draft
                        && i.Status != InvoiceStatus.Canceled
                        && i.Status != InvoiceStatus.Paid)
            .Select(i => new { i.Balance, i.DueDate, i.IssueDate, i.Currency, i.ExchangeRate })
            .ToListAsync(cancellationToken);

        // Dövizli bakiye TL'ye çevrilmeden toplanırsa 1.000 USD ile 1.000 TL aynı kovaya
        // düşer. Rapor günü kuru yoksa faturanın kendi kuruna düşülür.
        var rateCache = new Dictionary<string, decimal>(StringComparer.Ordinal);

        async Task<decimal> RateFor(string currency, decimal booked)
        {
            if (ExchangeRate.IsBase(currency)) return 1m;
            if (rateCache.TryGetValue(currency, out var cached)) return cached;

            var rate = await exchangeRates.GetRateAsync(currency, asOf, ct: cancellationToken)
                       ?? booked;

            rateCache[currency] = rate;
            return rate;
        }

        var invoices = new List<(long Balance, DateOnly Due)>(open.Count);

        foreach (var invoice in open)
        {
            var rate = await RateFor(invoice.Currency, invoice.ExchangeRate);

            invoices.Add((
                CurrencyConversion.ToBase(invoice.Balance, rate),
                invoice.DueDate ?? invoice.IssueDate));
        }

        var buckets = new (string Label, int Min, int Max)[]
        {
            ("Vadesi gelmedi", int.MinValue, 0),
            ("1-30 gün", 1, 30),
            ("31-60 gün", 31, 60),
            ("61-90 gün", 61, 90),
            ("90+ gün", 91, int.MaxValue),
        };

        var rows = buckets.Select(b =>
        {
            var matching = invoices.Where(i =>
            {
                var age = asOf.DayNumber - i.Due.DayNumber;
                return age >= b.Min && age <= b.Max;
            }).ToList();

            return new ArAgingBucket(b.Label, matching.Count, matching.Sum(i => i.Balance));
        }).ToList();

        return new ArAgingResult(rows, invoices.Sum(i => i.Balance), invoices.Count, asOf);
    }
}

// ── Ortak: hesap bakiyeleri ──────────────────────────────────────────────────

internal sealed record AccountBalance(string Code, string Name, AccountType Type, long Balance);

/// <summary>
/// Hesap bakiyelerini yevmiyeden hesaplar (önbelleklenmiş <c>LedgerAccount.Balance</c> yerine) —
/// böylece raporlar tarih aralığına göre doğru sonuç verir ve önbellek sapması raporu bozmaz.
/// </summary>
internal static class AccountBalanceReader
{
    /// <summary>Hesap bakiyelerini okur.</summary>
    /// <param name="excludeClosing">
    /// Yıl sonu kapanış devirlerini dışarıda bırakır. Gelir tablosu için zorunludur: kapanış
    /// sonuç hesaplarını sıfırladığı için kapanmış bir yılın gelir tablosu aksi hâlde
    /// baştan sona sıfır çıkar.
    /// </param>
    public static async Task<IReadOnlyList<AccountBalance>> ReadAsync(
        IApplicationDbContext db, DateOnly? from = null, DateOnly? to = null,
        CancellationToken cancellationToken = default, bool excludeClosing = false)
    {
        var journals = GetTrialBalanceHandler.FilterByDate(db.LedgerJournals.AsNoTracking(), from, to);
        if (excludeClosing) journals = journals.Where(j => j.Type != JournalEntryType.Closing);

        var debits = await journals
            .GroupBy(j => j.DebitAccountId)
            .Select(g => new { AccountId = g.Key, Total = g.Sum(x => x.BaseAmount) })
            .ToListAsync(cancellationToken);

        var credits = await journals
            .GroupBy(j => j.CreditAccountId)
            .Select(g => new { AccountId = g.Key, Total = g.Sum(x => x.BaseAmount) })
            .ToListAsync(cancellationToken);

        var accounts = await db.LedgerAccounts.AsNoTracking()
            .Select(a => new { a.Id, a.Code, a.Name, a.Type })
            .ToListAsync(cancellationToken);

        var debitMap = debits.ToDictionary(d => d.AccountId, d => d.Total);
        var creditMap = credits.ToDictionary(c => c.AccountId, c => c.Total);

        return accounts.Select(a =>
        {
            var debit = debitMap.GetValueOrDefault(a.Id);
            var credit = creditMap.GetValueOrDefault(a.Id);
            var balance = LedgerAccount.IsDebitNormal(a.Type) ? debit - credit : credit - debit;
            return new AccountBalance(a.Code, a.Name, a.Type, balance);
        }).ToList();
    }
}
