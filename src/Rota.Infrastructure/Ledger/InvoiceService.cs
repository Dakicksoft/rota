using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Fatura servisi. Muhasebe etkileri Tekdüzen Hesap Planı üzerinden yürür:
/// kesim → <c>120 / 600 + 391</c>, tahsilat → <c>100 / 120</c>.
/// </summary>
public sealed class InvoiceService(
    IApplicationDbContext db,
    ILedgerService ledger,
    IExchangeRateService exchangeRates,
    IExchangeDifferenceService exchangeDifferences,
    INumberSequenceService numbers,
    IOptions<EInvoice.EInvoiceSettings> eInvoiceOptions,
    IDateTime dateTime) : IInvoiceService
{
    public async Task<LedgerInvoice> CreateAsync(
        IReadOnlyList<InvoiceLineInput> lines, Guid? customerId = null, string? customerType = null,
        Guid? orderId = null, DateOnly? dueDate = null, string? notes = null,
        VatWithholdingInput? withholding = null,
        CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(dateTime.Now);

        var invoice = LedgerInvoice.Create(
            await NextInvoiceNumberAsync(today, cancellationToken), today, customerId, customerType,
            orderId, dueDate ?? today.AddDays(14), notes: notes);

        db.LedgerInvoices.Add(invoice);

        var items = lines.Select((l, i) => LedgerInvoiceItem.Create(
                invoice.Id, l.Description, l.UnitPrice, l.Quantity, l.TaxRate, l.Discount, l.Unit, i + 1))
            .ToList();

        db.LedgerInvoiceItems.AddRange(items);

        var applied = withholding ?? await CustomerWithholdingAsync(customerId, customerType, cancellationToken);
        invoice.SetWithholding(applied.Code, applied.Numerator, applied.Denominator, items);

        await db.SaveChangesAsync(cancellationToken);
        return invoice;
    }

    public async Task<int> MarkOverdueAsync(CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(dateTime.Now);

        // Yalnızca aday durumlar çekilir; tüm fatura tablosunu tarayıp bellekte elemek
        // birkaç yıl sonra gece turunu dakikalara çıkarır.
        var candidates = await db.LedgerInvoices
            .Where(i => (i.Status == InvoiceStatus.Sent
                         || i.Status == InvoiceStatus.Viewed
                         || i.Status == InvoiceStatus.Partial)
                        && i.DueDate != null && i.DueDate < today)
            .ToListAsync(cancellationToken);

        var marked = candidates.Count(invoice => invoice.MarkOverdueIfDue(today));

        if (marked > 0) await db.SaveChangesAsync(cancellationToken);
        return marked;
    }

    public async Task<bool> SetWithholdingAsync(
        Guid invoiceId, VatWithholdingInput withholding, CancellationToken cancellationToken = default)
    {
        var invoice = await db.LedgerInvoices.FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return false;

        var items = await db.LedgerInvoiceItems
            .Where(i => i.InvoiceId == invoiceId)
            .ToListAsync(cancellationToken);

        try
        {
            invoice.SetWithholding(
                withholding.Code, withholding.Numerator, withholding.Denominator, items);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return false;
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Carinin varsayılan tevkifatı. Belirlenmiş alıcı olmak carinin özelliğidir; her
    /// fatura kesiminde operatörün hatırlamasını beklemek tevkifatın en sık atlandığı yer.
    /// </summary>
    private async Task<VatWithholdingInput> CustomerWithholdingAsync(
        Guid? customerId, string? customerType, CancellationToken cancellationToken)
    {
        if (customerId is not { } id || customerType == "vendor") return VatWithholdingInput.None;

        var contact = await db.Contacts.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new { c.WithholdingCode, c.WithholdingNumerator, c.WithholdingDenominator })
            .FirstOrDefaultAsync(cancellationToken);

        return contact is { WithholdingNumerator: > 0 }
            ? new VatWithholdingInput(
                contact.WithholdingCode, contact.WithholdingNumerator, contact.WithholdingDenominator)
            : VatWithholdingInput.None;
    }

    public async Task<LedgerInvoice?> CreateFromOrderAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return null;

        // Aynı sipariş için taslak fatura varsa yenisini üretme — gözlemci/elle tetikleme aynı
        // siparişi iki kez faturalandırmasın.
        var existing = await db.LedgerInvoices
            .FirstOrDefaultAsync(i => i.OrderId == orderId && i.Status == InvoiceStatus.Draft, cancellationToken);
        if (existing is not null) return existing;

        var lines = new List<InvoiceLineInput>();

        // 1) Teslimat bedeli: siparişe bağlı satın alınmış teklif (PurchaseRate) esas alınır.
        var purchase = await db.PurchaseRates.AsNoTracking()
            .Where(p => p.OrderId == orderId)
            .OrderByDescending(p => p.Created)
            .FirstOrDefaultAsync(cancellationToken);

        if (purchase is { Amount: > 0 })
            lines.Add(new InvoiceLineInput("Taşıma / teslimat hizmeti", purchase.Amount));

        // 2) Kolilerin beyan değerleri (mağaza siparişinde ürün bedelleri buradan gelir).
        var parcels = await db.Parcels.AsNoTracking()
            .Where(p => p.PayloadId == order.PayloadId && p.DeclaredValue != null && p.DeclaredValue > 0)
            .Select(p => new { p.Name, p.DeclaredValue })
            .ToListAsync(cancellationToken);

        foreach (var parcel in parcels)
            lines.Add(new InvoiceLineInput(parcel.Name, parcel.DeclaredValue!.Value));

        // 3) Ek hizmet ücretleri (bekleme, ekstra durak, hamaliye…). Yalnızca müşteriden
        // tahsil edilecek, faturalanabilir işaretli ve henüz faturalanmamış kalemler girer;
        // taşıyıcıya ödenenler (ChargeParty.Carrier) hakedişe aittir, müşteri faturasına değil.
        var charges = await db.OrderCharges
            .Where(c => c.OrderId == orderId
                        && c.Party == ChargeParty.Customer
                        && c.IsBillable
                        && c.InvoiceId == null
                        && c.Amount > 0)
            .ToListAsync(cancellationToken);

        foreach (var charge in charges)
            lines.Add(new InvoiceLineInput(charge.Description, charge.Amount));

        if (lines.Count == 0) return null;

        var invoice = await CreateAsync(
            lines, order.CustomerId, order.CustomerType, orderId,
            notes: $"Sipariş {order.PublicId}", cancellationToken: cancellationToken);

        // Faturalanan kalemler işaretlenir — ikinci bir fatura aynı bekleme ücretini tekrar almasın.
        if (invoice is not null && charges.Count > 0)
        {
            foreach (var charge in charges) charge.AttachInvoice(invoice.Id);
            await db.SaveChangesAsync(cancellationToken);
        }

        return invoice;
    }

    public async Task<bool> RecogniseRevenueAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        var invoice = await db.LedgerInvoices.FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null || invoice.RevenueRecognized || invoice.Status == InvoiceStatus.Canceled) return false;
        if (invoice.Total <= 0) return false;

        // Döviz faturasında kur kesim gününde donar: sonradan değişen kur bu kaydı
        // etkilemez, aradaki fark ayrı bir gelir/gider olarak doğar.
        if (!ExchangeRate.IsBase(invoice.Currency))
        {
            var issueRate = await exchangeRates.GetRateAsync(
                invoice.Currency, invoice.IssueDate, ct: cancellationToken);

            if (issueRate is null)
                throw new InvalidOperationException(
                    $"{invoice.IssueDate:dd.MM.yyyy} tarihi için {invoice.Currency} kuru bulunamadı; "
                    + "faturayı deftere işlemeden önce kur tablosunu güncelleyin.");

            invoice.SetExchangeRate(issueRate.Value);
        }

        // KDV hariç tutar gelire, KDV ayrı bir pasif hesaba gider — tek kayıt üç hesabı
        // etkileyemeyeceği için iki kayıt yazılır (ikisi de aynı işlem sınırında).
        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            ChartOfAccounts.AccountsReceivable, ChartOfAccounts.DomesticSales, invoice.Subtotal,
            $"Fatura {invoice.Number} — satış geliri", JournalEntryType.Revenue,
            invoice.IssueDate, invoice.Currency, invoice.Number, invoice.Id, "invoice",
            ExchangeRate: invoice.ExchangeRate), cancellationToken);

        // Tevkifatlı faturada KDV'nin tevkif edilen kısmı satıcının hesabına hiç girmez:
        // alıcı o tutarı kendi beyanıyla doğrudan idareye öder. 391'e tamamını yazmak,
        // hiç doğmayacak bir KDV borcu yaratır ve beyanname mizanla tutmaz.
        if (invoice.CollectedVat > 0)
            await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
                ChartOfAccounts.AccountsReceivable, ChartOfAccounts.CalculatedVat, invoice.CollectedVat,
                invoice.WithheldVat > 0
                    ? $"Fatura {invoice.Number} — hesaplanan KDV (tevkifat sonrası)"
                    : $"Fatura {invoice.Number} — hesaplanan KDV",
                JournalEntryType.Revenue,
                invoice.IssueDate, invoice.Currency, invoice.Number, invoice.Id, "invoice",
                ExchangeRate: invoice.ExchangeRate), cancellationToken);

        invoice.MarkRevenueRecognized();
        if (invoice.Status == InvoiceStatus.Draft) invoice.MarkSent(dateTime.Now);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> RecordPaymentAsync(
        Guid invoiceId, long amount, string cashAccountCode = ChartOfAccounts.Cash,
        CancellationToken cancellationToken = default)
    {
        var invoice = await db.LedgerInvoices.FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return false;

        // Gelir tahakkuku yapılmamışsa önce o yazılır; aksi hâlde tahsilat 120'yi alacaklandırırken
        // hesap hiç borçlanmamış olur ve alıcılar bakiyesi negatife düşer.
        if (!invoice.RevenueRecognized)
            await RecogniseRevenueAsync(invoiceId, cancellationToken);

        if (!invoice.RecordPayment(amount, dateTime.Now)) return false;

        var paymentDate = DateOnly.FromDateTime(dateTime.Now);

        // Tahsilat günün kuruyla, alacağın kapanışı faturanın kuruyla değerlenir; ikisi
        // arasındaki boşluk kambiyo kârı ya da zararıdır.
        var settlementRate = await ResolvePaymentRateAsync(invoice, paymentDate, cancellationToken);

        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            cashAccountCode, ChartOfAccounts.AccountsReceivable, amount,
            $"Fatura {invoice.Number} tahsilatı", JournalEntryType.InvoicePayment,
            paymentDate, invoice.Currency, invoice.Number,
            invoice.Id, "invoice", ExchangeRate: settlementRate), cancellationToken);

        await db.SaveChangesAsync(cancellationToken);

        if (!ExchangeRate.IsBase(invoice.Currency))
            await exchangeDifferences.RecordSettlementAsync(
                invoice.Id, "invoice", invoice.Number, invoice.Currency, amount,
                invoice.EffectiveRate, settlementRate, ExposureKind.Receivable,
                paymentDate, cancellationToken);

        return true;
    }

    /// <summary>
    /// Ödeme günü kuru; bulunamazsa faturanın kendi kuru kullanılır. Tahsilatı kur
    /// eksikliği yüzünden durdurmak para girişini kayıt dışı bırakırdı — fark sıfır
    /// çıkar, kur sonradan girilince dönem sonu değerlemesi düzeltir.
    /// </summary>
    private async Task<decimal> ResolvePaymentRateAsync(
        LedgerInvoice invoice, DateOnly paymentDate, CancellationToken cancellationToken)
    {
        if (ExchangeRate.IsBase(invoice.Currency)) return 1m;

        var rate = await exchangeRates.GetRateAsync(
            invoice.Currency, paymentDate, ct: cancellationToken);

        return rate ?? invoice.EffectiveRate;
    }

    /// <summary>
    /// Fatura numarası: <c>RTA</c> + yıl + 6 haneli sıra (GİB'in 3 harf seri + 13 hane biçimine uyar).
    /// Sıra, ilgili yılın fatura sayısından türetilir.
    /// </summary>
    /// <summary>
    /// Fatura numarası GİB biçiminde üretilir (3 seri + 4 yıl + 9 sıra). Seri mükellefe
    /// özeldir ve yapılandırmadan gelir; sıra numarası sayaç tablosundan.
    /// </summary>
    private async Task<string> NextInvoiceNumberAsync(DateOnly today, CancellationToken cancellationToken) =>
        DocumentNumbers.Invoice(
            today.Year,
            await numbers.NextAsync(NumberSequenceKinds.Invoice, today.Year, cancellationToken),
            eInvoiceOptions.Value.InvoiceSeries);
}
