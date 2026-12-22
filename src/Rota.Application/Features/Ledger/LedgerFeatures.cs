using System.Linq.Expressions;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Application.Features.Ledger;

// ── DTO'lar ──────────────────────────────────────────────────────────────────

public sealed record LedgerAccountDto(
    Guid Id, string PublicId, string Code, string Name, string? Description,
    AccountType Type, long Balance, string Currency, bool IsSystemAccount, bool IsActive);

public sealed record LedgerJournalDto(
    Guid Id, string PublicId, string Number, Guid DebitAccountId, Guid CreditAccountId,
    string? DebitAccountCode, string? CreditAccountCode, long Amount, string Currency,
    string? Description, DateOnly EntryDate, JournalEntryType Type, string? Reference);

public sealed record InvoiceItemDto(
    Guid Id, string Description, decimal Quantity, string? Unit, long UnitPrice,
    long Discount, decimal TaxRate, long LineTotal, long TaxAmount, int Sequence);

public sealed record LedgerInvoiceDto(
    Guid Id, string PublicId, string Number, Guid? CustomerId, string? CustomerType, Guid? OrderId,
    DateOnly IssueDate, DateOnly? DueDate, long Subtotal, long TaxTotal, long Total,
    long AmountPaid, long Balance, string Currency, InvoiceStatus Status,
    bool RevenueRecognized, string? EInvoiceStatus, Guid? Ettn, DateTime? Created,
    string? WithholdingCode, int WithholdingNumerator, int WithholdingDenominator,
    long WithheldVat, long CollectedVat);

public sealed record LedgerInvoiceDetailDto(LedgerInvoiceDto Invoice, IReadOnlyList<InvoiceItemDto> Items);

public sealed record LedgerWalletDto(
    Guid Id, string PublicId, Guid SubjectId, string SubjectType, string Name,
    long Balance, string Currency, WalletStatus Status);

public sealed record TransactionDto(
    Guid Id, string PublicId, Guid? WalletId, TransactionDirection Direction, TransactionStatus Status,
    long Amount, string Currency, long? BalanceAfter, string Type, string? Description, DateTime? SettledAt);

internal static class LedgerProjections
{
    public static readonly Expression<Func<LedgerAccount, LedgerAccountDto>> AccountToDto = a =>
        new LedgerAccountDto(a.Id, a.PublicId, a.Code, a.Name, a.Description, a.Type, a.Balance,
            a.Currency, a.IsSystemAccount, a.IsActive);

    public static readonly Expression<Func<LedgerInvoice, LedgerInvoiceDto>> InvoiceToDto = i =>
        new LedgerInvoiceDto(i.Id, i.PublicId, i.Number, i.CustomerId, i.CustomerType, i.OrderId,
            i.IssueDate, i.DueDate, i.Subtotal, i.TaxTotal, i.Total, i.AmountPaid, i.Balance,
            i.Currency, i.Status, i.RevenueRecognized, i.EInvoiceStatus, i.Ettn, i.Created,
            i.WithholdingCode, i.WithholdingNumerator, i.WithholdingDenominator,
            i.WithheldVat, i.TaxTotal - i.WithheldVat);

    public static readonly Expression<Func<LedgerInvoiceItem, InvoiceItemDto>> ItemToDto = i =>
        new InvoiceItemDto(i.Id, i.Description, i.Quantity, i.Unit, i.UnitPrice, i.Discount,
            i.TaxRate, i.LineTotal, i.TaxAmount, i.Sequence);

    public static readonly Expression<Func<LedgerWallet, LedgerWalletDto>> WalletToDto = w =>
        new LedgerWalletDto(w.Id, w.PublicId, w.SubjectId, w.SubjectType, w.Name, w.Balance,
            w.Currency, w.Status);

    public static readonly Expression<Func<Transaction, TransactionDto>> TransactionToDto = t =>
        new TransactionDto(t.Id, t.PublicId, t.WalletId, t.Direction, t.Status, t.Amount,
            t.Currency, t.BalanceAfter, t.Type, t.Description, t.SettledAt);
}

// ── Hesap planı ──────────────────────────────────────────────────────────────

public sealed record GetLedgerAccountsQuery(AccountType? Type = null, bool ActiveOnly = false)
    : IRequest<IReadOnlyList<LedgerAccountDto>>;

internal sealed class GetLedgerAccountsHandler(IApplicationDbContext db)
    : IRequestHandler<GetLedgerAccountsQuery, IReadOnlyList<LedgerAccountDto>>
{
    public async ValueTask<IReadOnlyList<LedgerAccountDto>> Handle(GetLedgerAccountsQuery request, CancellationToken cancellationToken)
    {
        var query = db.LedgerAccounts.AsNoTracking();
        if (request.Type is { } type) query = query.Where(a => a.Type == type);
        if (request.ActiveOnly) query = query.Where(a => a.IsActive);

        return await query.OrderBy(a => a.Code)
            .Select(LedgerProjections.AccountToDto)
            .ToListAsync(cancellationToken);
    }
}

/// <summary>Şirketin Tekdüzen hesap planını kurar (idempotent).</summary>
public sealed record ProvisionAccountsCommand : IRequest<int>;

internal sealed class ProvisionAccountsHandler(ILedgerService ledger) : IRequestHandler<ProvisionAccountsCommand, int>
{
    public async ValueTask<int> Handle(ProvisionAccountsCommand request, CancellationToken cancellationToken) =>
        await ledger.ProvisionDefaultAccountsAsync(cancellationToken);
}

public sealed record RecalculateAccountBalanceCommand(Guid AccountId) : IRequest<long>;

internal sealed class RecalculateAccountBalanceHandler(ILedgerService ledger)
    : IRequestHandler<RecalculateAccountBalanceCommand, long>
{
    public async ValueTask<long> Handle(RecalculateAccountBalanceCommand request, CancellationToken cancellationToken) =>
        await ledger.RecalculateBalanceAsync(request.AccountId, cancellationToken);
}

// ── Yevmiye ──────────────────────────────────────────────────────────────────

public sealed record GetJournalsQuery(
    int Page = 1, int PageSize = 50, DateOnly? From = null, DateOnly? To = null,
    JournalEntryType? Type = null) : IRequest<PaginatedResult<LedgerJournalDto>>;

internal sealed class GetJournalsHandler(IApplicationDbContext db)
    : IRequestHandler<GetJournalsQuery, PaginatedResult<LedgerJournalDto>>
{
    public async ValueTask<PaginatedResult<LedgerJournalDto>> Handle(GetJournalsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.LedgerJournals.AsNoTracking();
        if (request.From is { } from) query = query.Where(j => j.EntryDate >= from);
        if (request.To is { } to) query = query.Where(j => j.EntryDate <= to);
        if (request.Type is { } type) query = query.Where(j => j.Type == type);

        var ordered = query.OrderByDescending(j => j.EntryDate).ThenByDescending(j => j.Created);
        var total = await ordered.CountAsync(cancellationToken);

        // Hesap kodları ayrı okunup eşlenir — yevmiye tablosunda FK olmadığından join yerine
        // küçük bir sözlük kullanmak hem basit hem hızlı.
        var rows = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
        var accountIds = rows.SelectMany(r => new[] { r.DebitAccountId, r.CreditAccountId }).Distinct().ToList();
        var codes = await db.LedgerAccounts.AsNoTracking()
            .Where(a => accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Code, cancellationToken);

        var items = rows.Select(j => new LedgerJournalDto(
                j.Id, j.PublicId, j.Number, j.DebitAccountId, j.CreditAccountId,
                codes.GetValueOrDefault(j.DebitAccountId), codes.GetValueOrDefault(j.CreditAccountId),
                j.Amount, j.Currency, j.Description, j.EntryDate, j.Type, j.Reference))
            .ToList();

        return new PaginatedResult<LedgerJournalDto>(items, total, page, size);
    }
}

/// <summary>Elle çift taraflı kayıt (muhasebeci girişi).</summary>
public sealed record CreateManualJournalCommand(
    string DebitAccountCode, string CreditAccountCode, long Amount,
    string? Description = null, DateOnly? EntryDate = null, string? Reference = null)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateManualJournalValidator : AbstractValidator<CreateManualJournalCommand>
{
    public CreateManualJournalValidator()
    {
        RuleFor(x => x.DebitAccountCode).NotEmpty().WithMessage("Borç hesabı zorunludur.");
        RuleFor(x => x.CreditAccountCode).NotEmpty().WithMessage("Alacak hesabı zorunludur.")
            .NotEqual(x => x.DebitAccountCode).WithMessage("Borç ve alacak hesabı aynı olamaz.");
        RuleFor(x => x.Amount).GreaterThan(0).WithMessage("Tutar sıfırdan büyük olmalıdır.");
    }
}

internal sealed class CreateManualJournalHandler(IApplicationDbContext db, ILedgerService ledger)
    : IRequestHandler<CreateManualJournalCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateManualJournalCommand request, CancellationToken cancellationToken)
    {
        var journal = await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            request.DebitAccountCode, request.CreditAccountCode, request.Amount,
            request.Description, JournalEntryType.General, request.EntryDate,
            Reference: request.Reference, IsSystemEntry: false), cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        return journal.Id;
    }
}

// ── Faturalar ────────────────────────────────────────────────────────────────

public sealed record GetInvoicesQuery(
    int Page = 1, int PageSize = 50, InvoiceStatus? Status = null, Guid? CustomerId = null,
    string? Search = null) : IRequest<PaginatedResult<LedgerInvoiceDto>>;

internal sealed class GetInvoicesHandler(IApplicationDbContext db)
    : IRequestHandler<GetInvoicesQuery, PaginatedResult<LedgerInvoiceDto>>
{
    public async ValueTask<PaginatedResult<LedgerInvoiceDto>> Handle(GetInvoicesQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.LedgerInvoices.AsNoTracking();
        if (request.Status is { } status) query = query.Where(i => i.Status == status);
        if (request.CustomerId is { } customerId) query = query.Where(i => i.CustomerId == customerId);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim().ToLower();
            query = query.Where(i => i.Number.ToLower().Contains(s));
        }

        var ordered = query.OrderByDescending(i => i.IssueDate).ThenByDescending(i => i.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(LedgerProjections.InvoiceToDto)
            .ToListAsync(cancellationToken);

        return new PaginatedResult<LedgerInvoiceDto>(items, total, page, size);
    }
}

public sealed record GetInvoiceQuery(Guid Id) : IRequest<LedgerInvoiceDetailDto?>;

internal sealed class GetInvoiceHandler(IApplicationDbContext db)
    : IRequestHandler<GetInvoiceQuery, LedgerInvoiceDetailDto?>
{
    public async ValueTask<LedgerInvoiceDetailDto?> Handle(GetInvoiceQuery request, CancellationToken cancellationToken)
    {
        var invoice = await db.LedgerInvoices.AsNoTracking()
            .Where(i => i.Id == request.Id)
            .Select(LedgerProjections.InvoiceToDto)
            .FirstOrDefaultAsync(cancellationToken);

        if (invoice is null) return null;

        var items = await db.LedgerInvoiceItems.AsNoTracking()
            .Where(i => i.InvoiceId == request.Id)
            .OrderBy(i => i.Sequence)
            .Select(LedgerProjections.ItemToDto)
            .ToListAsync(cancellationToken);

        return new LedgerInvoiceDetailDto(invoice, items);
    }
}

public sealed record CreateInvoiceCommand(
    IReadOnlyList<InvoiceLineInput> Lines, Guid? CustomerId = null, string? CustomerType = null,
    Guid? OrderId = null, DateOnly? DueDate = null, string? Notes = null,
    VatWithholdingInput? Withholding = null)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateInvoiceValidator : AbstractValidator<CreateInvoiceCommand>
{
    public CreateInvoiceValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithMessage("En az bir fatura kalemi gereklidir.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(i => i.Description).NotEmpty().WithMessage("Kalem açıklaması zorunludur.");
            l.RuleFor(i => i.UnitPrice).GreaterThanOrEqualTo(0).WithMessage("Birim fiyat negatif olamaz.");
            l.RuleFor(i => i.Quantity).GreaterThan(0).WithMessage("Miktar sıfırdan büyük olmalıdır.");
            l.RuleFor(i => i.TaxRate).InclusiveBetween(0, 100).WithMessage("KDV oranı 0-100 arasında olmalıdır.");
        });

        RuleFor(x => x.Withholding)
            .Must(w => w is null || VatWithholding.IsValidRate(w.Numerator, w.Denominator))
            .WithMessage("Tevkifat oranı geçersiz; pay paydadan küçük olmalıdır (ör. 2/10).");
    }
}

internal sealed class CreateInvoiceHandler(IInvoiceService invoices) : IRequestHandler<CreateInvoiceCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateInvoiceCommand request, CancellationToken cancellationToken)
    {
        var invoice = await invoices.CreateAsync(
            request.Lines, request.CustomerId, request.CustomerType, request.OrderId,
            request.DueDate, request.Notes, request.Withholding, cancellationToken);

        return invoice.Id;
    }
}

public sealed record CreateInvoiceFromOrderCommand(Guid OrderId) : IRequest<Guid?>;

internal sealed class CreateInvoiceFromOrderHandler(IInvoiceService invoices)
    : IRequestHandler<CreateInvoiceFromOrderCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(CreateInvoiceFromOrderCommand request, CancellationToken cancellationToken) =>
        (await invoices.CreateFromOrderAsync(request.OrderId, cancellationToken))?.Id;
}

public sealed record RecordInvoicePaymentCommand(Guid InvoiceId, long Amount, string? AccountCode = null)
    : IRequest<bool>;

internal sealed class RecordInvoicePaymentHandler(IInvoiceService invoices)
    : IRequestHandler<RecordInvoicePaymentCommand, bool>
{
    public async ValueTask<bool> Handle(RecordInvoicePaymentCommand request, CancellationToken cancellationToken) =>
        await invoices.RecordPaymentAsync(
            request.InvoiceId, request.Amount,
            string.IsNullOrWhiteSpace(request.AccountCode) ? ChartOfAccounts.Cash : request.AccountCode,
            cancellationToken);
}

/// <summary>Taslak faturanın tevkifatını değiştirir; deftere işlenmiş faturada reddedilir.</summary>
public sealed record SetInvoiceWithholdingCommand(
    Guid InvoiceId, string? Code, int Numerator, int Denominator) : IRequest<bool>;

internal sealed class SetInvoiceWithholdingHandler(IInvoiceService invoices)
    : IRequestHandler<SetInvoiceWithholdingCommand, bool>
{
    public async ValueTask<bool> Handle(
        SetInvoiceWithholdingCommand request, CancellationToken cancellationToken) =>
        await invoices.SetWithholdingAsync(
            request.InvoiceId,
            new VatWithholdingInput(request.Code, request.Numerator, request.Denominator),
            cancellationToken);
}

/// <summary>Tevkifat ön tanımları — ekranda hızlı seçim için; motor bunları okumaz.</summary>
public sealed record GetWithholdingPresetsQuery : IRequest<IReadOnlyList<VatWithholdingPreset>>;

internal sealed class GetWithholdingPresetsHandler
    : IRequestHandler<GetWithholdingPresetsQuery, IReadOnlyList<VatWithholdingPreset>>
{
    public ValueTask<IReadOnlyList<VatWithholdingPreset>> Handle(
        GetWithholdingPresetsQuery request, CancellationToken cancellationToken) =>
        ValueTask.FromResult(VatWithholding.Presets);
}

public sealed record RecogniseInvoiceRevenueCommand(Guid InvoiceId) : IRequest<bool>;

internal sealed class RecogniseInvoiceRevenueHandler(IInvoiceService invoices)
    : IRequestHandler<RecogniseInvoiceRevenueCommand, bool>
{
    public async ValueTask<bool> Handle(RecogniseInvoiceRevenueCommand request, CancellationToken cancellationToken) =>
        await invoices.RecogniseRevenueAsync(request.InvoiceId, cancellationToken);
}

// ── Cüzdanlar ────────────────────────────────────────────────────────────────

public sealed record GetWalletsQuery(string? SubjectType = null, Guid? SubjectId = null)
    : IRequest<IReadOnlyList<LedgerWalletDto>>;

internal sealed class GetWalletsHandler(IApplicationDbContext db)
    : IRequestHandler<GetWalletsQuery, IReadOnlyList<LedgerWalletDto>>
{
    public async ValueTask<IReadOnlyList<LedgerWalletDto>> Handle(GetWalletsQuery request, CancellationToken cancellationToken)
    {
        var query = db.LedgerWallets.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.SubjectType))
        {
            var type = request.SubjectType.Trim().ToLower();
            query = query.Where(w => w.SubjectType == type);
        }
        if (request.SubjectId is { } subjectId) query = query.Where(w => w.SubjectId == subjectId);

        return await query.OrderBy(w => w.Name)
            .Select(LedgerProjections.WalletToDto)
            .ToListAsync(cancellationToken);
    }
}

public sealed record GetWalletTransactionsQuery(Guid WalletId, int Page = 1, int PageSize = 50)
    : IRequest<PaginatedResult<TransactionDto>>;

internal sealed class GetWalletTransactionsHandler(IApplicationDbContext db)
    : IRequestHandler<GetWalletTransactionsQuery, PaginatedResult<TransactionDto>>
{
    public async ValueTask<PaginatedResult<TransactionDto>> Handle(GetWalletTransactionsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var ordered = db.Transactions.AsNoTracking()
            .Where(t => t.WalletId == request.WalletId)
            .OrderByDescending(t => t.Created);

        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(LedgerProjections.TransactionToDto)
            .ToListAsync(cancellationToken);

        return new PaginatedResult<TransactionDto>(items, total, page, size);
    }
}

public sealed record CreateWalletCommand(Guid SubjectId, string SubjectType, string Name = "Ana Cüzdan")
    : IRequest<Guid>;

internal sealed class CreateWalletHandler(IWalletService wallets) : IRequestHandler<CreateWalletCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateWalletCommand request, CancellationToken cancellationToken) =>
        (await wallets.GetOrCreateWalletAsync(request.SubjectId, request.SubjectType, request.Name, cancellationToken)).Id;
}

public sealed record WalletDepositCommand(Guid WalletId, long Amount, string? Description = null)
    : IRequest<WalletOperationResult>;

internal sealed class WalletDepositHandler(IWalletService wallets)
    : IRequestHandler<WalletDepositCommand, WalletOperationResult>
{
    public async ValueTask<WalletOperationResult> Handle(WalletDepositCommand request, CancellationToken cancellationToken) =>
        await wallets.DepositAsync(request.WalletId, request.Amount, description: request.Description,
            cancellationToken: cancellationToken);
}

public sealed record WalletWithdrawCommand(Guid WalletId, long Amount, string? Description = null)
    : IRequest<WalletOperationResult>;

internal sealed class WalletWithdrawHandler(IWalletService wallets)
    : IRequestHandler<WalletWithdrawCommand, WalletOperationResult>
{
    public async ValueTask<WalletOperationResult> Handle(WalletWithdrawCommand request, CancellationToken cancellationToken) =>
        await wallets.WithdrawAsync(request.WalletId, request.Amount, description: request.Description,
            cancellationToken: cancellationToken);
}

public sealed record WalletTransferCommand(Guid FromWalletId, Guid ToWalletId, long Amount, string? Description = null)
    : IRequest<WalletOperationResult>;

internal sealed class WalletTransferHandler(IWalletService wallets)
    : IRequestHandler<WalletTransferCommand, WalletOperationResult>
{
    public async ValueTask<WalletOperationResult> Handle(WalletTransferCommand request, CancellationToken cancellationToken) =>
        await wallets.TransferAsync(request.FromWalletId, request.ToWalletId, request.Amount,
            request.Description, cancellationToken);
}

public sealed record FreezeWalletCommand(Guid WalletId, bool Freeze) : IRequest<bool>;

internal sealed class FreezeWalletHandler(IApplicationDbContext db) : IRequestHandler<FreezeWalletCommand, bool>
{
    public async ValueTask<bool> Handle(FreezeWalletCommand request, CancellationToken cancellationToken)
    {
        var wallet = await db.LedgerWallets.FirstOrDefaultAsync(w => w.Id == request.WalletId, cancellationToken);
        if (wallet is null) return false;

        if (request.Freeze) wallet.Freeze(); else wallet.Unfreeze();
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
