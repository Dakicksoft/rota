using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.Ledger.Periods;

public sealed record PeriodDto(
    int Year, int Month, string MonthName, string Status, string StatusLabel,
    bool AcceptsEntries, DateTimeOffset? ClosedAt, string? ClosedBy,
    DateTimeOffset? LockedAt, int ReopenCount, string? ReopenReason, string? Notes,
    int EntryCount, long Turnover);

/// <summary>Bir yılın dönem tablosu ve kapanış durumu.</summary>
/// <param name="Closed">Yıl sonu kapanış fişleri yazılmış mı.</param>
/// <param name="Transferred">Dönem sonucu geçmiş yıllara devredilmiş mi.</param>
public sealed record PeriodYearDto(
    int Year, bool Closed, bool Transferred, long NetProfit, long NetLoss,
    IReadOnlyList<PeriodDto> Periods);

// ── Yıl tablosu ──────────────────────────────────────────────────────────────

public sealed record GetAccountingPeriodsQuery(int? Year = null) : IRequest<PeriodYearDto>;

internal sealed class GetAccountingPeriodsHandler(
    IApplicationDbContext db, IAccountingPeriodService periods, IDateTime dateTime)
    : IRequestHandler<GetAccountingPeriodsQuery, PeriodYearDto>
{
    public async ValueTask<PeriodYearDto> Handle(
        GetAccountingPeriodsQuery request, CancellationToken cancellationToken)
    {
        var year = request.Year ?? dateTime.Now.Year;
        var rows = await periods.GetYearAsync(year, cancellationToken);

        // Ay başına hareket sayısı ve ciro: boş bir ayı kapatmak risksizdir, dolu ayı
        // kapatmadan önce muhasebecinin ne kadarlık hareketi bağladığını görmesi gerekir.
        var movements = await db.LedgerJournals.AsNoTracking()
            .Where(j => j.EntryDate.Year == year)
            .GroupBy(j => j.EntryDate.Month)
            .Select(g => new { Month = g.Key, Count = g.Count(), Total = g.Sum(x => x.BaseAmount) })
            .ToListAsync(cancellationToken);

        var closingEntries = await db.LedgerJournals.AsNoTracking()
            .CountAsync(j => j.Type == JournalEntryType.Closing && j.EntryDate.Year == year, cancellationToken);

        var (netProfit, netLoss) = await ResultAsync(db, year, cancellationToken);

        // Devir, kapanışın ertesi yılın 1 Ocak'ına yazdığı satırla anlaşılır.
        var transferred = await db.LedgerJournals.AsNoTracking()
            .AnyAsync(j => j.Type == JournalEntryType.Closing
                        && j.EntryDate == new DateOnly(year + 1, 1, 1), cancellationToken);

        return new PeriodYearDto(
            year, closingEntries > 0, transferred, netProfit, netLoss,
            rows.Select(p =>
            {
                var m = movements.FirstOrDefault(x => x.Month == p.Month);
                return new PeriodDto(
                    p.Year, p.Month, AccountingPeriod.MonthName(p.Month),
                    p.Status.ToString(), AccountingPeriod.StatusLabel(p.Status),
                    p.AcceptsEntries, p.ClosedAt, p.ClosedBy, p.LockedAt,
                    p.ReopenCount, p.ReopenReason, p.Notes,
                    m?.Count ?? 0, m?.Total ?? 0);
            }).ToList());
    }

    private static async Task<(long Profit, long Loss)> ResultAsync(
        IApplicationDbContext db, int year, CancellationToken ct)
    {
        var codes = new[] { ChartOfAccounts.NetProfitForPeriod, ChartOfAccounts.NetLossForPeriod };

        var accounts = await db.LedgerAccounts.AsNoTracking()
            .Where(a => codes.Contains(a.Code))
            .Select(a => new { a.Id, a.Code })
            .ToListAsync(ct);

        if (accounts.Count == 0) return (0, 0);

        var ids = accounts.Select(a => a.Id).ToList();
        var limit = new DateOnly(year, 12, 31);

        var movements = await db.LedgerJournals.AsNoTracking()
            .Where(j => j.EntryDate <= limit)
            .Where(j => ids.Contains(j.DebitAccountId) || ids.Contains(j.CreditAccountId))
            .Select(j => new { j.DebitAccountId, j.CreditAccountId, j.BaseAmount })
            .ToListAsync(ct);

        long BalanceOf(string code)
        {
            var id = accounts.First(a => a.Code == code).Id;
            var credits = movements.Where(m => m.CreditAccountId == id).Sum(m => m.BaseAmount);
            var debits = movements.Where(m => m.DebitAccountId == id).Sum(m => m.BaseAmount);
            return credits - debits; // 590/591 özkaynak: alacak bakiyeli
        }

        // 591 borçlandırıldığı için bakiyesi negatiftir; ekranda pozitif zarar olarak gösterilir.
        return (BalanceOf(ChartOfAccounts.NetProfitForPeriod),
                -BalanceOf(ChartOfAccounts.NetLossForPeriod));
    }
}

// ── Dönem kapat / kilitle / yeniden aç ───────────────────────────────────────

public sealed record CloseAccountingPeriodCommand(
    int Year, int Month, bool HardLock = false, string? Notes = null) : IRequest<PeriodResult>;

internal sealed class CloseAccountingPeriodHandler(IAccountingPeriodService periods)
    : IRequestHandler<CloseAccountingPeriodCommand, PeriodResult>
{
    public async ValueTask<PeriodResult> Handle(
        CloseAccountingPeriodCommand request, CancellationToken cancellationToken) =>
        await periods.CloseAsync(
            request.Year, request.Month, request.HardLock, request.Notes, cancellationToken);
}

public sealed record ReopenAccountingPeriodCommand(int Year, int Month, string Reason)
    : IRequest<PeriodResult>;

internal sealed class ReopenAccountingPeriodHandler(IAccountingPeriodService periods)
    : IRequestHandler<ReopenAccountingPeriodCommand, PeriodResult>
{
    public async ValueTask<PeriodResult> Handle(
        ReopenAccountingPeriodCommand request, CancellationToken cancellationToken) =>
        await periods.ReopenAsync(request.Year, request.Month, request.Reason, cancellationToken);
}

// ── Yıl sonu kapanışı ────────────────────────────────────────────────────────

public sealed record RunYearEndCloseCommand(int Year, long TaxProvision = 0, bool Post = false)
    : IRequest<YearEndCloseResult>;

internal sealed class RunYearEndCloseHandler(IAccountingPeriodService periods)
    : IRequestHandler<RunYearEndCloseCommand, YearEndCloseResult>
{
    public async ValueTask<YearEndCloseResult> Handle(
        RunYearEndCloseCommand request, CancellationToken cancellationToken) =>
        await periods.RunYearEndCloseAsync(
            request.Year, request.TaxProvision, request.Post, cancellationToken);
}

public sealed record TransferRetainedEarningsCommand(int Year) : IRequest<PeriodResult>;

internal sealed class TransferRetainedEarningsHandler(IAccountingPeriodService periods)
    : IRequestHandler<TransferRetainedEarningsCommand, PeriodResult>
{
    public async ValueTask<PeriodResult> Handle(
        TransferRetainedEarningsCommand request, CancellationToken cancellationToken) =>
        await periods.TransferToRetainedEarningsAsync(request.Year, post: true, cancellationToken);
}
