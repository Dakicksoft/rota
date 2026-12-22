using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Pricing;

namespace Rota.Application.Features.ServiceQuotes.PreviewQuote;

/// <summary>Bir tarifeye göre fiyat dökümünü hesaplar (kalıcı DEĞİL). Sepet/sipariş önizlemesi için.</summary>
public sealed record PreviewQuoteQuery(
    Guid ServiceRateId, double DistanceMeters, int DropCount,
    IReadOnlyList<QuoteParcelInput>? Parcels, long? CodAmount, DateTime? At,
    FreightMatrixInput? Freight = null) : IRequest<QuoteBreakdown?>;

internal sealed class PreviewQuoteHandler(IApplicationDbContext db) : IRequestHandler<PreviewQuoteQuery, QuoteBreakdown?>
{
    public async ValueTask<QuoteBreakdown?> Handle(PreviewQuoteQuery request, CancellationToken cancellationToken) =>
        await QuoteCalculator.ComputeAsync(
            db, request.ServiceRateId, request.DistanceMeters, request.DropCount,
            request.Parcels, request.CodAmount, request.At, cancellationToken, request.Freight);
}
