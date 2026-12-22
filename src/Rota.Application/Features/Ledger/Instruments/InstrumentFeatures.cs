using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Ledger.Instruments;

public sealed record InstrumentDto(
    Guid Id, string PublicId, InstrumentKind Kind, string KindLabel,
    InstrumentDirection Direction, string DirectionLabel,
    InstrumentStatus Status, string StatusLabel,
    string SerialNumber, long Amount, string Currency,
    DateOnly IssueDate, DateOnly DueDate, int DaysToDue, bool IsOverdue,
    string DrawerName, string? BankName, string? BankBranch,
    Guid? PartyId, string? PartyName, string? CollectionBank,
    DateTime? CollectedAt, DateTime? BouncedAt, string? BounceReason, string? Notes);

/// <summary>Vade dilimi — nakit akışının çek tarafı bu dökümden okunur.</summary>
public sealed record MaturityBucketDto(string Label, int Count, long Amount);

public sealed record InstrumentPortfolioDto(
    long InPortfolio, long AtBank, long OverdueAmount, int OverdueCount,
    long CollectedThisMonth, long BouncedOpen, long IssuedOpen,
    IReadOnlyList<MaturityBucketDto> Maturities);

// ── Listeleme ────────────────────────────────────────────────────────────────
public sealed record GetInstrumentsQuery(
    InstrumentDirection? Direction = null, InstrumentStatus? Status = null,
    Guid? PartyId = null, bool OpenOnly = false, int Page = 1, int PageSize = 25)
    : IRequest<PaginatedResult<InstrumentDto>>;

internal sealed class GetInstrumentsHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetInstrumentsQuery, PaginatedResult<InstrumentDto>>
{
    public async ValueTask<PaginatedResult<InstrumentDto>> Handle(
        GetInstrumentsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);
        var today = DateOnly.FromDateTime(dateTime.Now);

        var query = db.NegotiableInstruments.AsNoTracking();

        if (request.Direction is { } direction) query = query.Where(i => i.Direction == direction);
        if (request.Status is { } status) query = query.Where(i => i.Status == status);
        if (request.PartyId is { } partyId) query = query.Where(i => i.PartyId == partyId);

        if (request.OpenOnly)
            query = query.Where(i =>
                i.Status == InstrumentStatus.InPortfolio
                || i.Status == InstrumentStatus.AtBankForCollection
                || i.Status == InstrumentStatus.Issued
                || i.Status == InstrumentStatus.Bounced);

        // Vadesi yaklaşan üstte: portföy ekranı sıradaki tahsilatla açılmalı.
        var ordered = query.OrderBy(i => i.DueDate);
        var total = await ordered.CountAsync(cancellationToken);

        var items = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);

        var names = await PartyNamesAsync(db, items, cancellationToken);

        return new PaginatedResult<InstrumentDto>(
            items.Select(i => Map(i, today, names)).ToList(), total, page, size);
    }

    internal static async Task<Dictionary<Guid, string>> PartyNamesAsync(
        IApplicationDbContext db, IReadOnlyList<NegotiableInstrument> items, CancellationToken ct)
    {
        var ids = items.Where(i => i.PartyId != null).Select(i => i.PartyId!.Value).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, string>();

        var contacts = await db.Contacts.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(ct);

        var vendors = await db.Vendors.AsNoTracking()
            .Where(v => ids.Contains(v.Id))
            .Select(v => new { v.Id, v.Name })
            .ToListAsync(ct);

        return contacts.Concat(vendors).GroupBy(x => x.Id)
            .ToDictionary(g => g.Key, g => g.First().Name);
    }

    internal static InstrumentDto Map(
        NegotiableInstrument i, DateOnly today, IReadOnlyDictionary<Guid, string> names) => new(
        i.Id, i.PublicId, i.Kind, NegotiableInstrument.Label(i.Kind),
        i.Direction, NegotiableInstrument.Label(i.Direction),
        i.Status, NegotiableInstrument.Label(i.Status),
        i.SerialNumber, i.Amount, i.Currency, i.IssueDate, i.DueDate,
        i.DaysToDue(today), i.IsOverdue(today), i.DrawerName, i.BankName, i.BankBranch,
        i.PartyId, i.PartyId is { } id ? names.GetValueOrDefault(id) : null,
        i.CollectionBank, i.CollectedAt, i.BouncedAt, i.BounceReason, i.Notes);
}

// ── Portföy özeti ────────────────────────────────────────────────────────────
public sealed record GetInstrumentPortfolioQuery : IRequest<InstrumentPortfolioDto>;

internal sealed class GetInstrumentPortfolioHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetInstrumentPortfolioQuery, InstrumentPortfolioDto>
{
    public async ValueTask<InstrumentPortfolioDto> Handle(
        GetInstrumentPortfolioQuery request, CancellationToken cancellationToken)
    {
        var now = dateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        var all = await db.NegotiableInstruments.AsNoTracking().ToListAsync(cancellationToken);

        var open = all.Where(i => i.IsOpen).ToList();

        // Vade dilimleri: nakit akışı sorusunun ("önümüzdeki ay parayı çevirebilir miyim")
        // çek tarafı budur.
        var buckets = new (string Label, Func<int, bool> Match)[]
        {
            ("Vadesi geçti", d => d < 0),
            ("Bu hafta", d => d is >= 0 and <= 7),
            ("15 gün", d => d is > 7 and <= 15),
            ("30 gün", d => d is > 15 and <= 30),
            ("30 gün sonrası", d => d > 30),
        };

        var receivable = open
            .Where(i => i.Direction == InstrumentDirection.Received)
            .Select(i => (Instrument: i, Days: i.DaysToDue(today)))
            .ToList();

        var maturities = buckets
            .Select(b =>
            {
                var matched = receivable.Where(x => b.Match(x.Days)).ToList();
                return new MaturityBucketDto(b.Label, matched.Count, matched.Sum(x => x.Instrument.Amount));
            })
            .Where(b => b.Count > 0)
            .ToList();

        return new InstrumentPortfolioDto(
            open.Where(i => i.Status == InstrumentStatus.InPortfolio).Sum(i => i.Amount),
            open.Where(i => i.Status == InstrumentStatus.AtBankForCollection).Sum(i => i.Amount),
            open.Where(i => i.IsOverdue(today)).Sum(i => i.Amount),
            open.Count(i => i.IsOverdue(today)),
            all.Where(i => i.Status == InstrumentStatus.Collected && i.CollectedAt >= monthStart)
                .Sum(i => i.Amount),
            open.Where(i => i.Status == InstrumentStatus.Bounced).Sum(i => i.Amount),
            open.Where(i => i.Status == InstrumentStatus.Issued).Sum(i => i.Amount),
            maturities);
    }
}

// ── Kayıt ve durum değişiklikleri ────────────────────────────────────────────
public sealed record RegisterInstrumentCommand(
    InstrumentKind Kind, InstrumentDirection Direction, string SerialNumber, long Amount,
    DateOnly IssueDate, DateOnly DueDate, string DrawerName,
    Guid? PartyId, string? PartyType, string? BankName, string? BankBranch,
    string? DrawerTaxNumber, string? Currency, string? Notes) : IRequest<Guid?>;

internal sealed class RegisterInstrumentHandler(IApplicationDbContext db, IInstrumentService instruments)
    : IRequestHandler<RegisterInstrumentCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(
        RegisterInstrumentCommand request, CancellationToken cancellationToken)
    {
        var instrument = NegotiableInstrument.Create(
            request.Kind, request.Direction, request.SerialNumber, request.Amount,
            request.IssueDate, request.DueDate, request.DrawerName,
            request.PartyId, request.PartyType, request.BankName, request.BankBranch,
            request.DrawerTaxNumber, request.Currency, request.Notes);

        db.NegotiableInstruments.Add(instrument);
        await db.SaveChangesAsync(cancellationToken);

        // Kayıt anında muhasebe kaydı da atılır: çek alındığı an cari borç kapanır.
        var result = request.Direction == InstrumentDirection.Received
            ? await instruments.ReceiveAsync(instrument.Id, cancellationToken)
            : await instruments.IssueAsync(instrument.Id, cancellationToken);

        return result.Success ? instrument.Id : null;
    }
}

public sealed record InstrumentActionCommand(
    Guid Id, string Action, string? Bank = null, string? Reason = null,
    Guid? VendorId = null, string? CashAccountCode = null) : IRequest<InstrumentResult>;

internal sealed class InstrumentActionHandler(IInstrumentService instruments)
    : IRequestHandler<InstrumentActionCommand, InstrumentResult>
{
    public async ValueTask<InstrumentResult> Handle(
        InstrumentActionCommand request, CancellationToken cancellationToken) =>
        request.Action.ToLowerInvariant() switch
        {
            "collection" => await instruments.SendToCollectionAsync(
                request.Id, request.Bank ?? "—", cancellationToken),

            "collect" => await instruments.CollectAsync(
                request.Id, request.CashAccountCode ?? ChartOfAccounts.Bank, cancellationToken),

            "bounce" => string.IsNullOrWhiteSpace(request.Reason)
                ? InstrumentResult.Fail("Karşılıksız gerekçesi zorunlu.")
                : await instruments.BounceAsync(request.Id, request.Reason, cancellationToken),

            "endorse" => request.VendorId is { } vendorId
                ? await instruments.EndorseAsync(request.Id, vendorId, cancellationToken)
                : InstrumentResult.Fail("Ciro için tedarikçi seçilmeli."),

            "return" => await instruments.ReturnToDrawerAsync(request.Id, cancellationToken),

            "pay" => await instruments.PayAsync(
                request.Id, request.CashAccountCode ?? ChartOfAccounts.Bank, cancellationToken),

            _ => InstrumentResult.Fail($"Bilinmeyen işlem: {request.Action}"),
        };
}
