using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.Portal;

/// <summary>Portalda listelenen fatura satırı.</summary>
public sealed record PortalInvoiceDto(
    Guid Id, string Number, DateOnly IssueDate, DateOnly? DueDate,
    long Total, long AmountPaid, long Balance, string Currency,
    string Status, string StatusLabel, bool Overdue);

/// <summary>
/// Müşterinin kendi faturaları.
///
/// <para><b>Taslak faturalar gösterilmiyor:</b> henüz kesinleşmemiş, tutarı değişebilecek
/// bir belgeyi müşteriye göstermek, sonradan değişince güven sorunu yaratır. Müşteri
/// yalnızca kendisine gönderilmiş faturaları görüyor.</para>
/// </summary>
public sealed record GetPortalInvoicesQuery(Guid CustomerId) : IRequest<IReadOnlyList<PortalInvoiceDto>>;

internal sealed class GetPortalInvoicesHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetPortalInvoicesQuery, IReadOnlyList<PortalInvoiceDto>>
{
    public async ValueTask<IReadOnlyList<PortalInvoiceDto>> Handle(
        GetPortalInvoicesQuery request, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(dateTime.Now);

        var rows = await db.LedgerInvoices.AsNoTracking()
            .Where(i => i.CustomerId == request.CustomerId && i.Status != InvoiceStatus.Draft)
            .OrderByDescending(i => i.IssueDate)
            .ThenByDescending(i => i.Number)
            .Select(i => new
            {
                i.Id, i.Number, i.IssueDate, i.DueDate,
                i.Total, i.AmountPaid, i.Balance, i.Currency, i.Status,
            })
            .ToListAsync(cancellationToken);

        return rows.Select(i => new PortalInvoiceDto(
            i.Id, i.Number, i.IssueDate, i.DueDate,
            i.Total, i.AmountPaid, i.Balance, i.Currency,
            i.Status.ToString(), StatusLabel(i.Status),
            // Gecikme hesabı burada: müşterinin en çok baktığı bilgi bu ve istemcide
            // hesaplamak, tarayıcının saatine güvenmek demekti.
            i.DueDate is { } due && due < today && i.Balance > 0)).ToList();
    }

    private static string StatusLabel(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Draft => "Taslak",
        InvoiceStatus.Sent => "Gönderildi",
        InvoiceStatus.Viewed => "Görüntülendi",
        InvoiceStatus.Partial => "Kısmen ödendi",
        InvoiceStatus.Paid => "Ödendi",
        InvoiceStatus.Overdue => "Vadesi geçti",
        InvoiceStatus.Canceled => "İptal",
        _ => status.ToString(),
    };
}

/// <summary>
/// Faturanın PDF'i. Sahiplik burada doğrulanıyor: fatura müşteriye ait değilse
/// <c>null</c> dönüyor ve uç 404 veriyor.
/// </summary>
public sealed record GetPortalInvoicePdfQuery(Guid InvoiceId, Guid CustomerId) : IRequest<byte[]?>;

internal sealed class GetPortalInvoicePdfHandler(
    IApplicationDbContext db, IDocumentPdfService pdf, ICurrentUserAccessor currentUser)
    : IRequestHandler<GetPortalInvoicePdfQuery, byte[]?>
{
    public async ValueTask<byte[]?> Handle(
        GetPortalInvoicePdfQuery request, CancellationToken cancellationToken)
    {
        var invoice = await db.LedgerInvoices.AsNoTracking()
            .FirstOrDefaultAsync(
                i => i.Id == request.InvoiceId
                     && i.CustomerId == request.CustomerId
                     && i.Status != InvoiceStatus.Draft,
                cancellationToken);

        if (invoice is null) return null;

        var lines = await db.LedgerInvoiceItems.AsNoTracking()
            .Where(x => x.InvoiceId == invoice.Id)
            .Select(x => new InvoiceLine(
                x.Description, x.Quantity, x.Unit, x.UnitPrice, x.Discount, x.TaxRate, x.LineTotal))
            .ToListAsync(cancellationToken);

        // Düzenleyen bilgisi kiracının kendi şirket kaydından; belgede kimin kestiği
        // yazmazsa fatura hiçbir işe yaramaz.
        var company = await db.Companies.AsNoTracking()
            .Where(c => c.Id == currentUser.CompanyId)
            .Select(c => new { c.Name, c.TaxNumber })
            .FirstOrDefaultAsync(cancellationToken);

        var customer = await db.Contacts.AsNoTracking()
            .Where(c => c.Id == request.CustomerId)
            .Select(c => new { c.Name, c.TaxNumber })
            .FirstOrDefaultAsync(cancellationToken);

        return pdf.RenderInvoice(new InvoiceDocument(
            new DocumentIssuer(company?.Name ?? "", company?.TaxNumber, null, null),
            invoice.Number,
            customer?.Name ?? "",
            customer?.TaxNumber,
            invoice.IssueDate, invoice.DueDate, invoice.Currency,
            lines,
            invoice.Subtotal, invoice.TaxTotal, invoice.WithheldVat,
            invoice.Total, invoice.AmountPaid, invoice.Balance,
            invoice.Status.ToString(), invoice.Notes));
    }
}
