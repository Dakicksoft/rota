using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Application.Features.Ledger.Banking;

public sealed record BankAccountDto(
    Guid Id, string PublicId, string Name, string BankName, string? Branch,
    string? Iban, string Currency, string LedgerAccountCode, long Balance,
    DateOnly? LastStatementDate, bool IsActive, int UnmatchedCount);

public sealed record BankTransactionDto(
    Guid Id, Guid BankAccountId, DateOnly TransactionDate, string Description,
    string? Reference, long Amount, bool IsIncoming, long? BalanceAfter,
    BankMatchStatus MatchStatus, string MatchStatusLabel,
    Guid? MatchedId, string? MatchedType, string? MatchNote);

public sealed record MatchSuggestionDto(
    Guid TargetId, string TargetType, string DocumentNo, string PartyName,
    long OutstandingAmount, DateOnly? DueDate, int Score, string Reason, bool IsConfident);

// ── Hesaplar ─────────────────────────────────────────────────────────────────
public sealed record GetBankAccountsQuery : IRequest<IReadOnlyList<BankAccountDto>>;

internal sealed class GetBankAccountsHandler(IApplicationDbContext db)
    : IRequestHandler<GetBankAccountsQuery, IReadOnlyList<BankAccountDto>>
{
    public async ValueTask<IReadOnlyList<BankAccountDto>> Handle(
        GetBankAccountsQuery request, CancellationToken cancellationToken)
    {
        var accounts = await db.BankAccounts.AsNoTracking()
            .OrderBy(a => a.Name).ToListAsync(cancellationToken);

        var pending = await db.BankTransactions.AsNoTracking()
            .Where(t => t.MatchStatus == BankMatchStatus.Unmatched
                        || t.MatchStatus == BankMatchStatus.Suggested)
            .GroupBy(t => t.BankAccountId)
            .Select(g => new { AccountId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.AccountId, x => x.Count, cancellationToken);

        return accounts.Select(a => new BankAccountDto(
            a.Id, a.PublicId, a.Name, a.BankName, a.Branch, a.Iban, a.Currency,
            a.LedgerAccountCode, a.Balance, a.LastStatementDate, a.IsActive,
            pending.GetValueOrDefault(a.Id))).ToList();
    }
}

public sealed record CreateBankAccountCommand(
    string Name, string BankName, string? Branch, string? Iban, string? AccountNumber,
    string? Currency, string? LedgerAccountCode, long OpeningBalance) : IRequest<Guid>;

internal sealed class CreateBankAccountHandler(IApplicationDbContext db)
    : IRequestHandler<CreateBankAccountCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateBankAccountCommand request, CancellationToken cancellationToken)
    {
        var account = BankAccount.Create(
            request.Name, request.BankName, request.Branch, request.Iban,
            request.AccountNumber, request.Currency, request.LedgerAccountCode,
            request.OpeningBalance);

        db.BankAccounts.Add(account);
        await db.SaveChangesAsync(cancellationToken);
        return account.Id;
    }
}

// ── Hareketler ───────────────────────────────────────────────────────────────
public sealed record GetBankTransactionsQuery(
    Guid? BankAccountId = null, BankMatchStatus? Status = null, int Page = 1, int PageSize = 50)
    : IRequest<PaginatedResult<BankTransactionDto>>;

internal sealed class GetBankTransactionsHandler(IApplicationDbContext db)
    : IRequestHandler<GetBankTransactionsQuery, PaginatedResult<BankTransactionDto>>
{
    public async ValueTask<PaginatedResult<BankTransactionDto>> Handle(
        GetBankTransactionsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.BankTransactions.AsNoTracking();
        if (request.BankAccountId is { } accountId) query = query.Where(t => t.BankAccountId == accountId);
        if (request.Status is { } status) query = query.Where(t => t.MatchStatus == status);

        var ordered = query.OrderByDescending(t => t.TransactionDate).ThenByDescending(t => t.Created);
        var total = await ordered.CountAsync(cancellationToken);

        var items = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);

        return new PaginatedResult<BankTransactionDto>(
            items.Select(t => new BankTransactionDto(
                t.Id, t.BankAccountId, t.TransactionDate, t.Description, t.Reference,
                t.Amount, t.IsIncoming, t.BalanceAfter, t.MatchStatus,
                BankTransaction.Label(t.MatchStatus), t.MatchedId, t.MatchedType, t.MatchNote)).ToList(),
            total, page, size);
    }
}

// ── İçe aktarma ve eşleştirme ────────────────────────────────────────────────
public sealed record ImportStatementCommand(Guid BankAccountId, string Csv, bool AutoMatch = true)
    : IRequest<StatementImportResult>;

internal sealed class ImportStatementHandler(IBankStatementService statements)
    : IRequestHandler<ImportStatementCommand, StatementImportResult>
{
    public async ValueTask<StatementImportResult> Handle(
        ImportStatementCommand request, CancellationToken cancellationToken) =>
        await statements.ImportCsvAsync(
            request.BankAccountId, request.Csv, request.AutoMatch, cancellationToken);
}

public sealed record GetMatchSuggestionsQuery(Guid TransactionId)
    : IRequest<IReadOnlyList<MatchSuggestionDto>>;

internal sealed class GetMatchSuggestionsHandler(IBankStatementService statements)
    : IRequestHandler<GetMatchSuggestionsQuery, IReadOnlyList<MatchSuggestionDto>>
{
    public async ValueTask<IReadOnlyList<MatchSuggestionDto>> Handle(
        GetMatchSuggestionsQuery request, CancellationToken cancellationToken)
    {
        var suggestions = await statements.SuggestAsync(request.TransactionId, cancellationToken);

        return suggestions
            .Take(10)
            .Select(s => new MatchSuggestionDto(
                s.Candidate.TargetId, s.Candidate.TargetType, s.Candidate.DocumentNo,
                s.Candidate.PartyName, s.Candidate.OutstandingAmount, s.Candidate.DueDate,
                s.Score, s.Reason, s.IsConfident))
            .ToList();
    }
}

public sealed record MatchTransactionCommand(Guid TransactionId, Guid TargetId, string TargetType)
    : IRequest<MatchResult>;

internal sealed class MatchTransactionHandler(IBankStatementService statements)
    : IRequestHandler<MatchTransactionCommand, MatchResult>
{
    public async ValueTask<MatchResult> Handle(
        MatchTransactionCommand request, CancellationToken cancellationToken) =>
        await statements.MatchAsync(
            request.TransactionId, request.TargetId, request.TargetType, cancellationToken);
}

public sealed record UnmatchTransactionCommand(Guid TransactionId) : IRequest<MatchResult>;

internal sealed class UnmatchTransactionHandler(IBankStatementService statements)
    : IRequestHandler<UnmatchTransactionCommand, MatchResult>
{
    public async ValueTask<MatchResult> Handle(
        UnmatchTransactionCommand request, CancellationToken cancellationToken) =>
        await statements.UnmatchAsync(request.TransactionId, cancellationToken);
}

public sealed record IgnoreTransactionCommand(Guid TransactionId, string Reason) : IRequest<MatchResult>;

internal sealed class IgnoreTransactionHandler(IBankStatementService statements)
    : IRequestHandler<IgnoreTransactionCommand, MatchResult>
{
    public async ValueTask<MatchResult> Handle(
        IgnoreTransactionCommand request, CancellationToken cancellationToken) =>
        await statements.IgnoreAsync(request.TransactionId, request.Reason, cancellationToken);
}
