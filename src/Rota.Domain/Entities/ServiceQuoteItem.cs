using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Fiyat teklifi kalemi (Fleetbase <c>ServiceQuoteItem</c>) — teklifin bir satırı
/// (taşıma/COD/yoğun saat…). Şirkete bağlıdır.</summary>
public sealed class ServiceQuoteItem : BaseEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid ServiceQuoteId { get; private set; }
    public string Code { get; private set; } = null!;
    public string Details { get; private set; } = null!;
    public long Amount { get; private set; }          // kuruş
    public string Currency { get; private set; } = "TRY";

    private ServiceQuoteItem() { }

    public static ServiceQuoteItem Create(Guid serviceQuoteId, string code, string details, long amount, string currency) =>
        new()
        {
            ServiceQuoteId = serviceQuoteId,
            Code = code.Trim().ToUpperInvariant(),
            Details = details.Trim(),
            Amount = amount,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
        };
}
