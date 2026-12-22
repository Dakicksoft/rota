using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Kur farkının muhasebeleştirilmesi ve dönem sonu değerlemesi.
/// </summary>
public sealed class ExchangeDifferenceService(
    IApplicationDbContext db,
    ILedgerService ledger,
    IExchangeRateService rates,
    IDateTime dateTime) : IExchangeDifferenceService
{
    private const string SourceType = "fx-difference";

    public async Task<ExchangeDifference?> RecordSettlementAsync(
        Guid documentId, string documentType, string documentNo, string currency,
        long amount, decimal bookedRate, decimal settlementRate, ExposureKind exposure,
        DateOnly entryDate, CancellationToken ct = default)
    {
        if (ExchangeRate.IsBase(currency)) return null;

        var difference = CurrencyConversion.Compute(amount, bookedRate, settlementRate, exposure);
        if (difference.IsZero) return difference;

        await PostAsync(difference, documentId, documentType, documentNo,
            $"{documentNo} {difference.Label} ({bookedRate:0.####} → {settlementRate:0.####})",
            entryDate, ct);

        await db.SaveChangesAsync(ct);
        return difference;
    }

    public async Task<RevaluationResult> RevalueAsync(
        DateOnly asOf, bool post = false, CancellationToken ct = default)
    {
        var lines = new List<RevaluationLine>();
        var skipped = new List<string>();

        // Kur önbelleği: aynı para birimi için tekrar tekrar sorgulanmasın.
        var rateCache = new Dictionary<string, decimal?>(StringComparer.Ordinal);

        async Task<decimal?> RateFor(string currency)
        {
            if (rateCache.TryGetValue(currency, out var cached)) return cached;

            var value = await rates.GetRateAsync(currency, asOf, RateKind.ForexBuying, ct);
            rateCache[currency] = value;
            return value;
        }

        var invoices = await db.LedgerInvoices
            .Where(i => i.Balance > 0
                        && i.Currency != ExchangeRate.BaseCurrency
                        && i.Status != InvoiceStatus.Draft
                        && i.Status != InvoiceStatus.Canceled
                        && i.Status != InvoiceStatus.Refunded
                        && i.IssueDate <= asOf)
            .ToListAsync(ct);

        var settlements = await db.CarrierSettlements
            .Where(s => s.Status == SettlementStatus.Approved
                        && s.Currency != ExchangeRate.BaseCurrency
                        && s.IssueDate <= asOf)
            .ToListAsync(ct);

        var customerNames = await PartyNamesAsync(
            invoices.Where(i => i.CustomerId is not null).Select(i => i.CustomerId!.Value), ct);

        var vendorNames = await db.Vendors.AsNoTracking()
            .Where(v => settlements.Select(s => s.VendorId).Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.Name, ct);

        var posted = 0;
        long gain = 0;
        long loss = 0;

        async Task ProcessAsync(
            Guid id, string type, string number, string party, string currency, long open,
            decimal bookedRate, ExposureKind exposure, Action<decimal> markRevalued)
        {
            if (await RateFor(currency) is not { } valuationRate)
            {
                skipped.Add($"{number}: {asOf:dd.MM.yyyy} için {currency} kuru yok.");
                return;
            }

            var difference = CurrencyConversion.Compute(open, bookedRate, valuationRate, exposure);

            lines.Add(new RevaluationLine(
                id, type, number, party, currency, open, bookedRate, valuationRate,
                difference.AmountBase, difference.IsGain));

            if (difference.IsGain) gain += difference.AmountBase; else loss += difference.AmountBase;

            if (!post || difference.IsZero) return;

            await PostAsync(difference, id, type, number,
                $"{number} dönem sonu değerleme {difference.Label} ({bookedRate:0.####} → {valuationRate:0.####})",
                asOf, ct);

            markRevalued(valuationRate);
            posted++;
        }

        foreach (var invoice in invoices)
            await ProcessAsync(invoice.Id, "invoice", invoice.Number,
                invoice.CustomerId is { } cid ? customerNames.GetValueOrDefault(cid, "") : "",
                invoice.Currency, invoice.Balance, invoice.EffectiveRate,
                ExposureKind.Receivable, rate => invoice.ApplyRevaluation(rate, asOf));

        foreach (var settlement in settlements)
        {
            var open = settlement.Total - settlement.AmountPaid;
            if (open <= 0) continue;

            await ProcessAsync(settlement.Id, "settlement", settlement.Number,
                vendorNames.GetValueOrDefault(settlement.VendorId, ""),
                settlement.Currency, open, settlement.EffectiveRate,
                ExposureKind.Payable, rate => settlement.ApplyRevaluation(rate, asOf));
        }

        if (post && posted > 0) await db.SaveChangesAsync(ct);

        return new RevaluationResult(asOf, lines, gain, loss, posted, skipped);
    }

    private async Task PostAsync(
        ExchangeDifference difference, Guid documentId, string documentType,
        string documentNo, string description, DateOnly entryDate, CancellationToken ct)
    {
        var (debit, credit) = difference.Accounts;

        // Fark zaten yerel para cinsindendir; kuru 1 geçilir, yoksa ikinci kez çevrilir.
        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            debit, credit, difference.AmountBase, description, JournalEntryType.General,
            entryDate, ExchangeRate.BaseCurrency, documentNo, documentId, SourceType), ct);
    }

    private async Task<Dictionary<Guid, string>> PartyNamesAsync(
        IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];

        return await db.Contacts.AsNoTracking()
            .Where(c => list.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);
    }

    /// <summary>Belgenin kaydedildiği kur yoksa bugünün kuruna düşülür.</summary>
    public Task<decimal?> ResolveTodayRateAsync(string currency, CancellationToken ct = default) =>
        rates.GetRateAsync(currency, DateOnly.FromDateTime(dateTime.Now), ct: ct);
}
