using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Fiyat teklifi (Fleetbase <c>ServiceQuote</c>) — bir tarifeye göre hesaplanmış fiyatlı anlık görüntü.
/// Satın alınırsa Transaction + <see cref="PurchaseRate"/> üretir. Kalemler
/// <see cref="ServiceQuoteItem"/>. Şirkete bağlıdır.
/// </summary>
public sealed class ServiceQuote : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string RequestId { get; private set; } = null!;
    public Guid? ServiceRateId { get; private set; }
    public Guid? PayloadId { get; private set; }
    public long Amount { get; private set; }          // kuruş
    public string Currency { get; private set; } = "TRY";
    public DateTime? ExpiresAt { get; private set; }
    public string? Meta { get; private set; }

    private ServiceQuote() { }

    public static ServiceQuote Create(
        long amount, string currency, Guid? serviceRateId = null, Guid? payloadId = null,
        DateTime? expiresAt = null, string? requestId = null) =>
        new()
        {
            PublicId = PublicIdGenerator.New("quote"),
            RequestId = string.IsNullOrWhiteSpace(requestId) ? Guid.CreateVersion7().ToString("N") : requestId.Trim(),
            Amount = amount,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            ServiceRateId = serviceRateId,
            PayloadId = payloadId,
            ExpiresAt = expiresAt,
        };

    /// <summary>
    /// Teklifi bir yüke bağlar. Teklif çoğu zaman yük oluşmadan önce (sepet aşamasında) hesaplanır;
    /// sipariş üretilirken geriye dönük olarak bağlanır.
    /// </summary>
    public void AttachPayload(Guid payloadId) => PayloadId = payloadId;
}
