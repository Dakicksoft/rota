using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Form Ba/Bs derleyicisi. Belgeleri toplar, haddi ve e-belge istisnasını saf hesap
/// katmanına (<see cref="BaBsForm"/>) bırakır.
/// </summary>
public sealed class BaBsService(IApplicationDbContext db) : IBaBsService
{
    public async Task<BaBsReport> BuildAsync(
        int year, int month, long? threshold = null, bool excludeElectronic = true,
        CancellationToken ct = default)
    {
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var limit = threshold ?? BaBsForm.DefaultThreshold;

        var sales = await SalesAsync(from, to, ct);
        var purchases = await PurchasesAsync(from, to, ct);

        return new BaBsReport(
            BaBsForm.Build(BaBsKind.Purchases, year, month, purchases, limit, excludeElectronic),
            BaBsForm.Build(BaBsKind.Sales, year, month, sales, limit, excludeElectronic),
            BaBsForm.DueDate(year, month));
    }

    /// <summary>
    /// Bs: kesilen satış faturaları. Taslak ve iptal faturalar bildirime girmez — henüz
    /// düzenlenmemiş ya da hükümsüz belgedir.
    /// </summary>
    private async Task<IReadOnlyList<BaBsDocument>> SalesAsync(
        DateOnly from, DateOnly to, CancellationToken ct)
    {
        var invoices = await db.LedgerInvoices.AsNoTracking()
            .Where(i => i.IssueDate >= from && i.IssueDate <= to
                        && i.Status != InvoiceStatus.Draft
                        && i.Status != InvoiceStatus.Canceled)
            .Select(i => new { i.Number, i.IssueDate, i.Subtotal, i.CustomerId, i.Ettn })
            .ToListAsync(ct);

        var customerIds = invoices.Where(i => i.CustomerId is not null)
            .Select(i => i.CustomerId!.Value).Distinct().ToList();

        var customers = await db.Contacts.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name, c.TaxNumber })
            .ToDictionaryAsync(c => c.Id, ct);

        return invoices.Select(i =>
        {
            var customer = i.CustomerId is { } id ? customers.GetValueOrDefault(id) : null;

            return new BaBsDocument(
                customer?.TaxNumber, customer?.Name ?? "Bilinmeyen cari", i.Number,
                i.IssueDate, i.Subtotal, i.Ettn is not null);
        }).ToList();
    }

    /// <summary>
    /// Ba: taşıyıcı hakedişleri ve masraf fişinin faturalı kalemleri. Fiş ve gider
    /// pusulası bildirime girmez; Ba yalnızca fatura ve benzeri belgeleri kapsar.
    /// </summary>
    private async Task<IReadOnlyList<BaBsDocument>> PurchasesAsync(
        DateOnly from, DateOnly to, CancellationToken ct)
    {
        var documents = new List<BaBsDocument>();

        var settlements = await db.CarrierSettlements.AsNoTracking()
            .Where(s => s.IssueDate >= from && s.IssueDate <= to
                        && s.Status != SettlementStatus.Draft
                        && s.Status != SettlementStatus.Cancelled)
            .Select(s => new { s.Number, s.IssueDate, s.Subtotal, s.VendorId })
            .ToListAsync(ct);

        var vendorIds = settlements.Select(s => s.VendorId).Distinct().ToList();

        var vendors = await db.Vendors.AsNoTracking()
            .Where(v => vendorIds.Contains(v.Id))
            .Select(v => new { v.Id, v.Name, v.TaxNumber })
            .ToDictionaryAsync(v => v.Id, ct);

        documents.AddRange(settlements.Select(s =>
        {
            var vendor = vendors.GetValueOrDefault(s.VendorId);

            // Hakediş kâğıt fatura karşılığıdır; e-belge işareti taşımaz.
            return new BaBsDocument(
                vendor?.TaxNumber, vendor?.Name ?? "Bilinmeyen tedarikçi", s.Number,
                s.IssueDate, s.Subtotal, false);
        }));

        var claimIds = await db.ExpenseClaims.AsNoTracking()
            .Where(c => c.ClaimDate >= from && c.ClaimDate <= to
                        && c.Status != ExpenseClaimStatus.Draft
                        && c.Status != ExpenseClaimStatus.Rejected)
            .Select(c => c.Id)
            .ToListAsync(ct);

        var lines = await db.ExpenseClaimLines.AsNoTracking()
            .Where(l => claimIds.Contains(l.ClaimId)
                        && (l.DocumentKind == ExpenseDocumentKind.Invoice
                            || l.DocumentKind == ExpenseDocumentKind.SelfEmployedVoucher))
            .Select(l => new
            {
                l.SupplierName, l.SupplierTaxNumber, l.DocumentNo, l.IncurredOn, l.NetAmount,
            })
            .ToListAsync(ct);

        documents.AddRange(lines.Select(l => new BaBsDocument(
            Contact.NormalizeTaxNumber(l.SupplierTaxNumber),
            string.IsNullOrWhiteSpace(l.SupplierName) ? "Bilinmeyen satıcı" : l.SupplierName,
            l.DocumentNo ?? "", l.IncurredOn, l.NetAmount, false)));

        return documents;
    }
}
