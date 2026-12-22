using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;
using Rota.Infrastructure.EInvoice;

namespace Rota.Api.Endpoints;

/// <summary>
/// Belge PDF'leri: bordro zarfı, sözleşme nüshası, mutabakat mektubu.
///
/// <para>Üçü de menüde ya da süreçte vaat edilmiş ama üretilmiyordu. Bordro zarfı
/// personele verilmesi gereken bir evrak, mutabakat mektubu karşı tarafa gönderilen bir
/// yazı; ekranda görünen tablo ikisinin yerini tutmaz.</para>
/// </summary>
public sealed class DocumentPdfEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1").WithTags("document-pdf").RequireAuthorization();

        group.MapGet("/payroll/payslips/{id:guid}/pdf", async (
                Guid id, IApplicationDbContext db, IDocumentPdfService pdf,
                IOptions<EInvoiceSettings> company, CancellationToken ct) =>
            {
                var payslip = await db.Payslips.AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == id, ct);

                if (payslip is null) return Results.NotFound();

                var employee = await db.Employees.AsNoTracking().IgnoreQueryFilters()
                    .Where(e => e.Id == payslip.EmployeeId && e.CompanyId == payslip.CompanyId)
                    .Select(e => new { e.FullName, e.Number, e.NationalId })
                    .FirstOrDefaultAsync(ct);

                var document = new PayslipDocument(
                    Issuer(company.Value),
                    employee?.FullName ?? "—", employee?.Number, employee?.NationalId,
                    payslip.Year, payslip.Month,
                    Earnings: [new PayslipLine("Brüt ücret", payslip.Gross)],
                    Deductions:
                    [
                        new PayslipLine("SGK işçi payı", payslip.SgkEmployee, IsDeduction: true),
                        new PayslipLine("İşsizlik işçi payı", payslip.UnemploymentEmployee, IsDeduction: true),
                        new PayslipLine("Gelir vergisi", payslip.IncomeTax, IsDeduction: true),
                        new PayslipLine("Damga vergisi", payslip.StampDuty, IsDeduction: true),
                    ],
                    payslip.NetPay, payslip.EmployerCost);

                return Results.File(
                    pdf.RenderPayslip(document), "application/pdf",
                    $"bordro-{payslip.Year}-{payslip.Month:00}.pdf");
            })
            .RequireAuthorization(Permissions.HrListEmployee)
            .WithSummary("Bordro zarfı (PDF)");

        group.MapGet("/contracts/{id:guid}/pdf", async (
                Guid id, IApplicationDbContext db, IDocumentPdfService pdf,
                IOptions<EInvoiceSettings> company, CancellationToken ct) =>
            {
                var contract = await db.Contracts.AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == id, ct);

                if (contract is null) return Results.NotFound();

                var terms = await db.ContractTerms.AsNoTracking()
                    .Where(t => t.ContractId == id)
                    .ToListAsync(ct);

                var document = new ContractDocument(
                    Issuer(company.Value), contract.Number, contract.Title,
                    Contract.Label(contract.Kind), contract.PartyName,
                    contract.StartsOn, contract.EndsOn, contract.Currency,
                    Summary:
                    [
                        new DocumentField("Durum", Contract.Label(contract.Status)),
                        new DocumentField("Otomatik uzama",
                            contract.AutoRenews ? $"{contract.RenewalMonths} ay" : "yok"),
                    ],
                    Terms: terms
                        .Select(t => new DocumentField(
                            Contract.Label(t.Type), FormatTerm(t, contract.Currency)))
                        .ToList(),
                    contract.Notes);

                return Results.File(
                    pdf.RenderContract(document), "application/pdf",
                    $"sozlesme-{contract.Number}.pdf");
            })
            .RequireAuthorization(Permissions.FreightListTariff)
            .WithSummary("Sözleşme nüshası (PDF)");

        group.MapGet("/reconciliations/{id:guid}/letter.pdf", async (
                Guid id, IApplicationDbContext db, IDocumentPdfService pdf,
                IOptions<EInvoiceSettings> company, CancellationToken ct) =>
            {
                var request = await db.ReconciliationRequests.AsNoTracking()
                    .FirstOrDefaultAsync(r => r.Id == id, ct);

                if (request is null) return Results.NotFound();

                var letter = new ReconciliationLetter(
                    Issuer(company.Value), request.Number, request.PartyName,
                    ReconciliationRequest.Label(request.Kind),
                    request.Year, request.Month, request.OurAmount, "TRY",
                    DateOnly.FromDateTime(request.SentAt ?? request.Created ?? DateTime.UtcNow),
                    // Jeton mektuba yazılmıyor: PDF e-postayla dolaşır, jeton ise karşı
                    // tarafın kimliği yerine geçiyor. Bağlantı ayrı gönderiliyor.
                    ResponseUrl: null);

                return Results.File(
                    pdf.RenderReconciliationLetter(letter), "application/pdf",
                    $"mutabakat-{request.Number}.pdf");
            })
            .RequireAuthorization(Permissions.LedgerListInvoice)
            .WithSummary("Mutabakat mektubu (PDF)");
    }

    private static DocumentIssuer Issuer(EInvoiceSettings settings) => DocumentIssuers.From(settings);

    /// <summary>
    /// Madde değeri türüne göre okunur: tutar kuruş, oran binde, gün sayısı adet.
    /// Hepsini ham sayı basmak sözleşmeyi okunmaz kılardı.
    /// </summary>
    private static string FormatTerm(ContractTerm term, string currency) => term.Type switch
    {
        ContractTermType.PaymentTermDays or ContractTermType.NoticePeriodDays => $"{term.Value} gün",
        ContractTermType.FreeWaitingMinutes => $"{term.Value} dakika",
        ContractTermType.FuelEscalationThreshold => $"binde {term.Value}",
        ContractTermType.MinimumMonthlyLoads => $"{term.Value} sefer",
        _ => $"{term.Value / 100m:N2} {currency}",
    };
}
