using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Pricing;

namespace Rota.Application.Features.ServiceQuotes.CreateServiceQuote;

/// <summary>Fiyat teklifini hesaplar ve kalıcı kaydeder (ServiceQuote + kalemler). 1 saat geçerli.</summary>
public sealed record CreateServiceQuoteCommand(
    Guid ServiceRateId, double DistanceMeters, int DropCount,
    IReadOnlyList<QuoteParcelInput>? Parcels, long? CodAmount, DateTime? At, Guid? PayloadId) : IRequest<CreateQuoteResult?>;

public sealed record CreateQuoteResult(Guid QuoteId, string PublicId, long Total, string Currency, IReadOnlyList<QuoteLine> Lines);

internal sealed class CreateServiceQuoteHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<CreateServiceQuoteCommand, CreateQuoteResult?>
{
    public async ValueTask<CreateQuoteResult?> Handle(CreateServiceQuoteCommand request, CancellationToken cancellationToken)
    {
        var breakdown = await QuoteCalculator.ComputeAsync(
            db, request.ServiceRateId, request.DistanceMeters, request.DropCount,
            request.Parcels, request.CodAmount, request.At, cancellationToken);
        if (breakdown is null)
            return null;

        var quote = ServiceQuote.Create(
            breakdown.Total, breakdown.Currency, request.ServiceRateId, request.PayloadId, expiresAt: dateTime.Now.AddHours(1));
        db.ServiceQuotes.Add(quote);

        foreach (var line in breakdown.Lines)
            db.ServiceQuoteItems.Add(ServiceQuoteItem.Create(quote.Id, line.Code, line.Details, line.Amount, line.Currency));

        await db.SaveChangesAsync(cancellationToken);
        return new CreateQuoteResult(quote.Id, quote.PublicId, breakdown.Total, breakdown.Currency, breakdown.Lines);
    }
}
