using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Application.Features.Ledger.CurrentAccount;

/// <summary>Cari hesap ekstresinin bir satırı.</summary>
/// <param name="Debit">Yerel para biriminde. Yabancı para belgesi çevrilmiş hâlde gelir.</param>
/// <param name="OriginalCurrency">Belgenin kendi para birimi; yerelse null.</param>
public sealed record StatementLineDto(
    DateOnly Date, string Kind, string KindLabel, string DocumentNo, string Description,
    long Debit, long Credit, long RunningBalance,
    string? OriginalCurrency = null, long OriginalAmount = 0, decimal Rate = 1m)
{
    /// <summary>Yabancı para belgesi mi — ekranda özgün tutar da gösterilir.</summary>
    public bool IsForeignCurrency =>
        !string.IsNullOrWhiteSpace(OriginalCurrency)
        && !OriginalCurrency.Equals("TRY", StringComparison.OrdinalIgnoreCase);
}

public sealed record CurrentAccountStatementDto(
    Guid PartyId, string PartyName, PartyKind Kind, DateOnly From, DateOnly To,
    long OpeningBalance, IReadOnlyList<StatementLineDto> Lines,
    long TotalDebit, long TotalCredit, long ClosingBalance,
    long BalanceAmount, string BalanceLabel, string Currency);

/// <summary>Cari listesi — kimin ne kadar bakiyesi var, tek bakışta.</summary>
public sealed record CurrentAccountSummaryDto(
    Guid PartyId, string PartyName, PartyKind Kind, long Balance,
    long BalanceAmount, string BalanceLabel, DateOnly? LastMovementAt);

// ── Ekstre ───────────────────────────────────────────────────────────────────
public sealed record GetCurrentAccountStatementQuery(
    Guid PartyId, PartyKind Kind, DateOnly? From = null, DateOnly? To = null)
    : IRequest<CurrentAccountStatementDto?>;

internal sealed class GetCurrentAccountStatementHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetCurrentAccountStatementQuery, CurrentAccountStatementDto?>
{
    public async ValueTask<CurrentAccountStatementDto?> Handle(
        GetCurrentAccountStatementQuery request, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(dateTime.Now);
        var to = request.To ?? today;
        // Varsayılan dönem cari yılın başından bugüne: ekstre alışkanlıkla böyle çıkarılır.
        var from = request.From ?? new DateOnly(to.Year, 1, 1);

        var party = await CurrentAccountReader.ResolvePartyAsync(db, request.PartyId, request.Kind, cancellationToken);
        if (party is null) return null;

        var movements = await CurrentAccountReader.MovementsAsync(
            db, request.PartyId, request.Kind, cancellationToken);

        var opening = CurrentAccountStatementBuilder.OpeningBalanceFrom(movements, from);

        var statement = CurrentAccountStatementBuilder.Build(
            request.PartyId, party.Name, request.Kind, from, to, opening, movements, party.Currency);

        return Map(statement);
    }

    internal static CurrentAccountStatementDto Map(CurrentAccountStatement s) => new(
        s.PartyId, s.PartyName, s.Kind, s.From, s.To, s.OpeningBalance,
        s.Lines.Select(l => new StatementLineDto(
            l.Date, l.Movement.Kind.ToString(),
            CurrentAccountStatementBuilder.Label(l.Movement.Kind),
            l.DocumentNo, l.Description, l.Debit, l.Credit, l.RunningBalance,
            l.Movement.OriginalCurrency, l.Movement.OriginalAmount, l.Movement.Rate)).ToList(),
        s.TotalDebit, s.TotalCredit, s.ClosingBalance, s.BalanceAmount, s.BalanceLabel, s.Currency);
}

// ── Cari listesi ─────────────────────────────────────────────────────────────
public sealed record GetCurrentAccountsQuery(PartyKind? Kind = null, bool OpenOnly = true)
    : IRequest<IReadOnlyList<CurrentAccountSummaryDto>>;

internal sealed class GetCurrentAccountsHandler(IApplicationDbContext db)
    : IRequestHandler<GetCurrentAccountsQuery, IReadOnlyList<CurrentAccountSummaryDto>>
{
    public async ValueTask<IReadOnlyList<CurrentAccountSummaryDto>> Handle(
        GetCurrentAccountsQuery request, CancellationToken cancellationToken)
    {
        var results = new List<CurrentAccountSummaryDto>();

        // Hareketler taraf başına değil, toplu okunuyor. Döngü içinde MovementsAsync
        // çağrılırken her müşteri ve tedarikçi için ayrı sorgular çalışıyordu: yüz carili
        // bir filoda ekran birkaç yüz sorgu açıyor ve cari sayısıyla doğrusal yavaşlıyordu.
        if (request.Kind is null or PartyKind.Customer)
        {
            var customers = await db.Contacts.AsNoTracking()
                .Where(c => c.Type == "customer")
                .Select(c => new { c.Id, c.Name })
                .ToListAsync(cancellationToken);

            var byParty = await CurrentAccountReader.MovementsByPartyAsync(
                db, customers.Select(c => c.Id).ToList(), PartyKind.Customer, cancellationToken);

            results.AddRange(customers.Select(c => Summarise(
                c.Id, c.Name, PartyKind.Customer,
                byParty.GetValueOrDefault(c.Id) ?? [])));
        }

        if (request.Kind is null or PartyKind.Vendor)
        {
            var vendors = await db.Vendors.AsNoTracking()
                .Select(v => new { v.Id, v.Name })
                .ToListAsync(cancellationToken);

            var byParty = await CurrentAccountReader.MovementsByPartyAsync(
                db, vendors.Select(v => v.Id).ToList(), PartyKind.Vendor, cancellationToken);

            results.AddRange(vendors.Select(v => Summarise(
                v.Id, v.Name, PartyKind.Vendor,
                byParty.GetValueOrDefault(v.Id) ?? [])));
        }

        // Bakiyesi kapalı cariyi listede tutmak, takip edilmesi gerekenleri gizler.
        if (request.OpenOnly) results = results.Where(r => r.Balance != 0).ToList();

        return results
            .OrderByDescending(r => Math.Abs(r.Balance))
            .ToList();
    }

    private static CurrentAccountSummaryDto Summarise(
        Guid id, string name, PartyKind kind, IReadOnlyList<StatementMovement> movements)
    {
        var balance = movements.Sum(m => m.Debit - m.Credit);

        return new CurrentAccountSummaryDto(
            id, name, kind, balance, Math.Abs(balance),
            balance switch { > 0 => "Borç", < 0 => "Alacak", _ => "Kapalı" },
            movements.Count == 0 ? null : movements.Max(m => m.Date));
    }
}

// ── Devir ────────────────────────────────────────────────────────────────────
public sealed record CurrentAccountOpeningDto(
    Guid PartyId, PartyKind Kind, long Amount, DateOnly AsOf, string? Notes);

public sealed record GetCurrentAccountOpeningQuery(Guid PartyId, PartyKind Kind)
    : IRequest<CurrentAccountOpeningDto?>;

internal sealed class GetCurrentAccountOpeningHandler(IApplicationDbContext db)
    : IRequestHandler<GetCurrentAccountOpeningQuery, CurrentAccountOpeningDto?>
{
    public async ValueTask<CurrentAccountOpeningDto?> Handle(
        GetCurrentAccountOpeningQuery request, CancellationToken cancellationToken) =>
        await db.CurrentAccountOpenings.AsNoTracking()
            .Where(o => o.PartyId == request.PartyId && o.Kind == request.Kind)
            .Select(o => new CurrentAccountOpeningDto(o.PartyId, o.Kind, o.Amount, o.AsOf, o.Notes))
            .FirstOrDefaultAsync(cancellationToken);
}

/// <summary>
/// Cari devrini kaydeder ya da günceller.
///
/// <para>Taraf başına tek kayıt: ikinci bir devir eklemek açılış bakiyesini sessizce ikiye
/// katlardı. Var olan kayıt üzerine yazılıyor.</para>
/// </summary>
/// <param name="Amount">
/// Kuruş, yerel para. Pozitif borç bakiye (taraf bize borçlu), negatif alacak bakiye.
/// Sıfır verilirse devir kaldırılır.
/// </param>
public sealed record SetCurrentAccountOpeningCommand(
    Guid PartyId, PartyKind Kind, long Amount, DateOnly AsOf, string? Notes = null)
    : IRequest<bool>;

internal sealed class SetCurrentAccountOpeningHandler(IApplicationDbContext db)
    : IRequestHandler<SetCurrentAccountOpeningCommand, bool>
{
    public async ValueTask<bool> Handle(
        SetCurrentAccountOpeningCommand request, CancellationToken cancellationToken)
    {
        var party = await CurrentAccountReader.ResolvePartyAsync(
            db, request.PartyId, request.Kind, cancellationToken);

        if (party is null) return false;

        var existing = await db.CurrentAccountOpenings
            .FirstOrDefaultAsync(o => o.PartyId == request.PartyId && o.Kind == request.Kind,
                cancellationToken);

        // Sıfır devir kayıt tutmaya değmez; yanlış girilen devri temizlemenin yolu bu.
        if (request.Amount == 0)
        {
            if (existing is not null) db.CurrentAccountOpenings.Remove(existing);
        }
        else if (existing is null)
        {
            db.CurrentAccountOpenings.Add(CurrentAccountOpening.Create(
                request.PartyId, request.Kind, request.Amount, request.AsOf, request.Notes));
        }
        else
        {
            existing.Update(request.Amount, request.AsOf, request.Notes);
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Dekont ───────────────────────────────────────────────────────────────────
public sealed record AdjustmentDto(
    Guid Id, string PublicId, long Amount, DateOnly EntryDate, string Description,
    string CounterAccountCode);

public sealed record GetAdjustmentsQuery(Guid PartyId, PartyKind Kind)
    : IRequest<IReadOnlyList<AdjustmentDto>>;

internal sealed class GetAdjustmentsHandler(IApplicationDbContext db)
    : IRequestHandler<GetAdjustmentsQuery, IReadOnlyList<AdjustmentDto>>
{
    public async ValueTask<IReadOnlyList<AdjustmentDto>> Handle(
        GetAdjustmentsQuery request, CancellationToken cancellationToken) =>
        await db.CurrentAccountAdjustments.AsNoTracking()
            .Where(a => a.PartyId == request.PartyId && a.Kind == request.Kind)
            .OrderByDescending(a => a.EntryDate)
            .Select(a => new AdjustmentDto(
                a.Id, a.PublicId, a.Amount, a.EntryDate, a.Description, a.CounterAccountCode))
            .ToListAsync(cancellationToken);
}

/// <summary>
/// Cari dekontu oluşturur — iade, ıskonto, silme, yuvarlama gibi faturaya bağlı olmayan
/// düzeltmeler.
///
/// <para>Yevmiye de yazılıyor: yalnızca cariye yazılan düzeltme yardımcı defteri büyük
/// defterden ayırırdı ve mizanda 120 toplamı cari bakiyelerle tutmazdı.</para>
/// </summary>
/// <param name="Amount">Kuruş. Pozitif borç (taraf borçlanır), negatif alacak.</param>
public sealed record CreateAdjustmentCommand(
    Guid PartyId, PartyKind Kind, long Amount, DateOnly EntryDate,
    string Description, string CounterAccountCode) : IRequest<Guid?>;

internal sealed class CreateAdjustmentHandler(IApplicationDbContext db, ILedgerService ledger)
    : IRequestHandler<CreateAdjustmentCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(
        CreateAdjustmentCommand request, CancellationToken cancellationToken)
    {
        if (request.Amount == 0) return null;

        var party = await CurrentAccountReader.ResolvePartyAsync(
            db, request.PartyId, request.Kind, cancellationToken);

        if (party is null) return null;

        var adjustment = CurrentAccountAdjustment.Create(
            request.PartyId, request.Kind, request.Amount, request.EntryDate,
            request.Description, request.CounterAccountCode);

        db.CurrentAccountAdjustments.Add(adjustment);

        // Cari hesabın defterdeki karşılığı müşteride 120, tedarikçide 320. Pozitif tutar
        // tarafı borçlandırır, negatif alacaklandırır; yevmiyenin bacakları buna göre yer
        // değiştiriyor.
        var partyAccount = request.Kind == PartyKind.Customer
            ? ChartOfAccounts.AccountsReceivable
            : ChartOfAccounts.AccountsPayable;

        var (debit, credit) = request.Amount > 0
            ? (partyAccount, request.CounterAccountCode)
            : (request.CounterAccountCode, partyAccount);

        var journal = await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            debit, credit, Math.Abs(request.Amount),
            $"Cari dekont — {request.Description}", JournalEntryType.General,
            request.EntryDate, "TRY", adjustment.PublicId,
            adjustment.Id, "adjustment"), cancellationToken);

        if (journal is not null) adjustment.AttachJournal(journal.Id);

        await db.SaveChangesAsync(cancellationToken);
        return adjustment.Id;
    }
}

/// <summary>
/// Cari hareketlerini veritabanından toplar.
///
/// <para><b>Neden yevmiye tek başına yetmiyor:</b> yevmiye kaydı 120/320 hesabına yazıyor
/// ama hangi müşteriye ait olduğunu taşımıyor — cari, kaynak belgeden (fatura, hakediş)
/// türetilir. Bu yüzden hareketler belgelerden okunur, yevmiye yalnızca tahsilat/ödeme
/// tarihini verir.</para>
/// </summary>
public static class CurrentAccountReader
{
    public sealed record PartyInfo(string Name, string Currency);

    public static async Task<PartyInfo?> ResolvePartyAsync(
        IApplicationDbContext db, Guid partyId, PartyKind kind, CancellationToken ct)
    {
        if (kind == PartyKind.Customer)
        {
            var contact = await db.Contacts.AsNoTracking()
                .Where(c => c.Id == partyId).Select(c => c.Name).FirstOrDefaultAsync(ct);

            return contact is null ? null : new PartyInfo(contact, "TRY");
        }

        var vendor = await db.Vendors.AsNoTracking()
            .Where(v => v.Id == partyId).Select(v => v.Name).FirstOrDefaultAsync(ct);

        return vendor is null ? null : new PartyInfo(vendor, "TRY");
    }

    public static async Task<IReadOnlyList<StatementMovement>> MovementsAsync(
        IApplicationDbContext db, Guid partyId, PartyKind kind, CancellationToken ct)
    {
        var movements = kind == PartyKind.Customer
            ? await CustomerMovementsAsync(db, partyId, ct)
            : await VendorMovementsAsync(db, partyId, ct);

        // Devir de bir hareket olarak akıyor: yürüyen bakiye, dönem süzgeci ve açılış
        // hesabı böylece ayrı bir kural yazmadan çalışıyor.
        var opening = await db.CurrentAccountOpenings.AsNoTracking()
            .FirstOrDefaultAsync(o => o.PartyId == partyId && o.Kind == kind, ct);

        var adjustments = await db.CurrentAccountAdjustments.AsNoTracking()
            .Where(a => a.PartyId == partyId && a.Kind == kind)
            .ToListAsync(ct);

        var all = movements.ToList();

        if (opening is not null && opening.Amount != 0) all.Add(opening.ToMovement());

        all.AddRange(adjustments.Select(a => a.ToMovement()));

        return all;
    }

    /// <summary>
    /// Birden çok tarafın hareketlerini <b>tek turda</b> okur — cari listesi için.
    ///
    /// <para><b>Neden ayrı:</b> liste her taraf için <see cref="MovementsAsync"/> çağırıyordu
    /// ve her çağrı kendi sorgularını açıyordu; yüz carili bir filoda ekran birkaç yüz sorgu
    /// çalıştırıyordu. Ekstre tek tarafı okuduğu için orada toplu okuma israf olurdu, bu
    /// yüzden iki yol ayrı duruyor.</para>
    ///
    /// <para>Aritmetik ikisinde de aynı olmak zorunda: listedeki bakiye ile ekstredeki
    /// kapanış birbirini tutmazsa hangisinin doğru olduğu anlaşılmaz. Bir test ikisini
    /// karşılaştırıyor.</para>
    /// </summary>
    public static async Task<Dictionary<Guid, List<StatementMovement>>> MovementsByPartyAsync(
        IApplicationDbContext db, List<Guid> partyIds, PartyKind kind, CancellationToken ct)
    {
        var result = new Dictionary<Guid, List<StatementMovement>>();
        if (partyIds.Count == 0) return result;

        void Add(Guid partyId, StatementMovement movement)
        {
            if (!result.TryGetValue(partyId, out var list))
                result[partyId] = list = [];

            list.Add(movement);
        }

        if (kind == PartyKind.Customer)
        {
            var invoices = await db.LedgerInvoices.AsNoTracking()
                .Where(i => i.CustomerId != null && partyIds.Contains(i.CustomerId.Value)
                            && i.Status != InvoiceStatus.Draft
                            && i.Status != InvoiceStatus.Canceled
                            && i.Status != InvoiceStatus.Refunded)
                .Select(i => new
                {
                    i.Id, i.Number, i.IssueDate, i.Total, i.Currency, i.CustomerId,
                    Rate = i.RevaluedRate ?? i.ExchangeRate,
                })
                .ToListAsync(ct);

            foreach (var invoice in invoices)
                Add(invoice.CustomerId!.Value, new StatementMovement(
                    invoice.IssueDate, StatementMovementKind.Invoice, invoice.Number,
                    "Satış faturası",
                    Debit: CurrencyConversion.ToBase(invoice.Total, invoice.Rate), Credit: 0,
                    invoice.Id, "invoice", invoice.Currency, invoice.Total, invoice.Rate));

            var ownerOf = invoices.ToDictionary(i => i.Id, i => i.CustomerId!.Value);
            var invoiceIds = ownerOf.Keys.ToList();

            var payments = await db.LedgerJournals.AsNoTracking()
                .Where(j => j.Type == JournalEntryType.InvoicePayment
                            && j.SourceType == "invoice"
                            && j.SourceId != null && invoiceIds.Contains(j.SourceId.Value))
                .Select(j => new
                {
                    j.EntryDate, j.Amount, j.BaseAmount, j.Currency, j.ExchangeRate,
                    j.Reference, j.SourceId,
                })
                .ToListAsync(ct);

            foreach (var payment in payments)
                if (ownerOf.TryGetValue(payment.SourceId!.Value, out var owner))
                    Add(owner, new StatementMovement(
                        payment.EntryDate, StatementMovementKind.InvoicePayment,
                        payment.Reference ?? "—", "Tahsilat",
                        Debit: 0, Credit: payment.BaseAmount, payment.SourceId, "invoice",
                        payment.Currency, payment.Amount, payment.ExchangeRate));

            foreach (var bankPayment in await BankMatchedPaymentsAsync(db, invoiceIds, "invoice", ct))
                if (bankPayment.SourceId is { } id && ownerOf.TryGetValue(id, out var owner))
                    Add(owner, bankPayment);
        }
        else
        {
            var settlements = await db.CarrierSettlements.AsNoTracking()
                .Where(s => partyIds.Contains(s.VendorId) && s.Status != SettlementStatus.Cancelled)
                .Select(s => new
                {
                    s.Id, s.Number, s.IssueDate, s.Total, s.AmountPaid, s.PaidAt, s.Currency,
                    s.VendorId, Rate = s.RevaluedRate ?? s.ExchangeRate,
                })
                .ToListAsync(ct);

            foreach (var settlement in settlements)
            {
                Add(settlement.VendorId, new StatementMovement(
                    settlement.IssueDate, StatementMovementKind.Settlement, settlement.Number,
                    "Taşıyıcı hakedişi", Debit: 0,
                    Credit: CurrencyConversion.ToBase(settlement.Total, settlement.Rate),
                    settlement.Id, "settlement",
                    settlement.Currency, settlement.Total, settlement.Rate));

                if (settlement.AmountPaid > 0)
                    Add(settlement.VendorId, new StatementMovement(
                        settlement.PaidAt is { } paidAt
                            ? DateOnly.FromDateTime(paidAt)
                            : settlement.IssueDate,
                        StatementMovementKind.SettlementPayment, settlement.Number,
                        "Hakediş ödemesi",
                        Debit: CurrencyConversion.ToBase(settlement.AmountPaid, settlement.Rate),
                        Credit: 0, settlement.Id, "settlement",
                        settlement.Currency, settlement.AmountPaid, settlement.Rate));
            }
        }

        var openings = await db.CurrentAccountOpenings.AsNoTracking()
            .Where(o => partyIds.Contains(o.PartyId) && o.Kind == kind && o.Amount != 0)
            .ToListAsync(ct);

        foreach (var opening in openings) Add(opening.PartyId, opening.ToMovement());

        var adjustments = await db.CurrentAccountAdjustments.AsNoTracking()
            .Where(a => partyIds.Contains(a.PartyId) && a.Kind == kind)
            .ToListAsync(ct);

        foreach (var adjustment in adjustments) Add(adjustment.PartyId, adjustment.ToMovement());

        return result;
    }

    private static async Task<IReadOnlyList<StatementMovement>> CustomerMovementsAsync(
        IApplicationDbContext db, Guid customerId, CancellationToken ct)
    {
        var invoices = await db.LedgerInvoices.AsNoTracking()
            // İade edilen fatura da borç doğurmaz. Kredi kontrolü, kambiyo farkı, uyarı
            // motoru ve banka eşleştirmesi Refunded'ı zaten dışlıyordu; yalnızca ekstre
            // dışlamıyor ve iade edilmiş faturayı tam borç sayıyordu.
            .Where(i => i.CustomerId == customerId
                        && i.Status != InvoiceStatus.Draft
                        && i.Status != InvoiceStatus.Canceled
                        && i.Status != InvoiceStatus.Refunded)
            .Select(i => new
            {
                i.Id, i.Number, i.IssueDate, i.Total, i.Currency,
                Rate = i.RevaluedRate ?? i.ExchangeRate,
            })
            .ToListAsync(ct);

        // Yabancı para faturası yerel karşılığıyla giriyor: çevrilmeden toplanırsa
        // 12.500 dolar 12.500 lira sayılır ve borç gerçeğin çok altında görünür.
        var movements = invoices
            .Select(i => new StatementMovement(
                i.IssueDate, StatementMovementKind.Invoice, i.Number, "Satış faturası",
                Debit: CurrencyConversion.ToBase(i.Total, i.Rate), Credit: 0, i.Id, "invoice",
                i.Currency, i.Total, i.Rate))
            .ToList();

        // Tahsilat tarihini yalnızca yevmiye taşıyor: faturadaki AmountPaid toplamdır,
        // ne zaman ödendiğini söylemez.
        var invoiceIds = invoices.Select(i => i.Id).ToList();

        var payments = await db.LedgerJournals.AsNoTracking()
            .Where(j => j.Type == JournalEntryType.InvoicePayment
                        && j.SourceType == "invoice"
                        && j.SourceId != null && invoiceIds.Contains(j.SourceId.Value))
            .Select(j => new
            {
                j.Id, j.EntryDate, j.Amount, j.BaseAmount, j.Currency, j.ExchangeRate,
                j.Reference, j.SourceId,
            })
            .ToListAsync(ct);

        // Yevmiye yerel karşılığı zaten saklıyor; Amount belgenin kendi kurundadır.
        movements.AddRange(payments.Select(p => new StatementMovement(
            p.EntryDate, StatementMovementKind.InvoicePayment, p.Reference ?? "—", "Tahsilat",
            Debit: 0, Credit: p.BaseAmount, p.SourceId, "invoice",
            p.Currency, p.Amount, p.ExchangeRate)));

        movements.AddRange(await BankMatchedPaymentsAsync(db, invoiceIds, "invoice", ct));

        return movements;
    }

    /// <summary>
    /// Bankadan eşleştirilmiş tahsilat/ödemeler.
    ///
    /// <para><b>Neden ayrı sorgu:</b> banka eşleşmesinin yevmiyesi kaynak olarak <b>banka
    /// hareketini</b> gösteriyor (<c>SourceType = "bank-transaction"</c>), belgeyi değil.
    /// Yalnızca <c>SourceType = "invoice"</c> süzülünce bu tahsilatlar ekstreye hiç
    /// düşmüyordu: para tahsil edilmiş, defterde 120 alacaklanmış, ama müşteri cari
    /// hesabında hâlâ borçlu görünüyordu — yardımcı defter büyük defterle ayrışıyordu.</para>
    ///
    /// <para>Bağ banka hareketi üzerinden kuruluyor; tutar yine yevmiyeden okunuyor ki
    /// yerel karşılık ve kur tek yerden gelsin.</para>
    /// </summary>
    private static async Task<List<StatementMovement>> BankMatchedPaymentsAsync(
        IApplicationDbContext db, List<Guid> documentIds, string matchedType, CancellationToken ct)
    {
        if (documentIds.Count == 0) return [];

        var matches = await db.BankTransactions.AsNoTracking()
            .Where(t => t.MatchStatus == BankMatchStatus.Matched
                        && t.MatchedType == matchedType
                        && t.MatchedId != null && documentIds.Contains(t.MatchedId.Value))
            .Select(t => new { t.Id, t.TransactionDate, t.Reference, t.MatchedId, t.IsIncoming })
            .ToListAsync(ct);

        if (matches.Count == 0) return [];

        var transactionIds = matches.Select(m => m.Id).ToList();

        var journals = await db.LedgerJournals.AsNoTracking()
            .Where(j => j.SourceType == "bank-transaction"
                        && j.SourceId != null && transactionIds.Contains(j.SourceId.Value))
            .Select(j => new { j.SourceId, j.Amount, j.BaseAmount, j.Currency, j.ExchangeRate })
            .ToListAsync(ct);

        var byTransaction = journals
            .Where(j => j.SourceId is not null)
            .GroupBy(j => j.SourceId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        var movements = new List<StatementMovement>();

        foreach (var match in matches)
        {
            if (!byTransaction.TryGetValue(match.Id, out var journal)) continue;

            // Gelen para müşteriden tahsilat (alacak), giden para tedarikçiye ödeme (borç).
            var incoming = match.IsIncoming;

            movements.Add(new StatementMovement(
                match.TransactionDate,
                incoming ? StatementMovementKind.InvoicePayment : StatementMovementKind.SettlementPayment,
                match.Reference ?? "—",
                incoming ? "Tahsilat (banka)" : "Ödeme (banka)",
                Debit: incoming ? 0 : journal.BaseAmount,
                Credit: incoming ? journal.BaseAmount : 0,
                match.MatchedId, matchedType,
                journal.Currency, journal.Amount, journal.ExchangeRate));
        }

        return movements;
    }

    private static async Task<IReadOnlyList<StatementMovement>> VendorMovementsAsync(
        IApplicationDbContext db, Guid vendorId, CancellationToken ct)
    {
        var settlements = await db.CarrierSettlements.AsNoTracking()
            .Where(s => s.VendorId == vendorId && s.Status != SettlementStatus.Cancelled)
            .Select(s => new
            {
                s.Id, s.Number, s.IssueDate, s.Total, s.AmountPaid, s.PaidAt, s.Currency,
                Rate = s.RevaluedRate ?? s.ExchangeRate,
            })
            .ToListAsync(ct);

        var movements = new List<StatementMovement>();

        foreach (var settlement in settlements)
        {
            // Hakediş bizim borcumuz: satıcı hesabını alacaklandırır.
            movements.Add(new StatementMovement(
                settlement.IssueDate, StatementMovementKind.Settlement, settlement.Number,
                "Taşıyıcı hakedişi", Debit: 0,
                Credit: CurrencyConversion.ToBase(settlement.Total, settlement.Rate),
                settlement.Id, "settlement",
                settlement.Currency, settlement.Total, settlement.Rate));

            if (settlement.AmountPaid > 0)
                movements.Add(new StatementMovement(
                    settlement.PaidAt is { } paidAt
                        ? DateOnly.FromDateTime(paidAt)
                        : settlement.IssueDate,
                    StatementMovementKind.SettlementPayment, settlement.Number, "Hakediş ödemesi",
                    Debit: CurrencyConversion.ToBase(settlement.AmountPaid, settlement.Rate),
                    Credit: 0, settlement.Id, "settlement",
                    settlement.Currency, settlement.AmountPaid, settlement.Rate));
        }

        return movements;
    }
}
