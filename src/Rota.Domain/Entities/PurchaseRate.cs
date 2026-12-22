using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Satın alınmış tarife (Fleetbase <c>PurchaseRate</c>) — bir siparişe eklenen, uzlaşılmış fiyat.
/// Teklif (<see cref="ServiceQuoteId"/>), ödeme (<see cref="TransactionId"/>, Faz 5) ve müşteriyle
/// ilişkilendirilir. Şirkete bağlıdır.
/// </summary>
public sealed class PurchaseRate : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid? OrderId { get; private set; }
    public Guid? PayloadId { get; private set; }
    public Guid? ServiceQuoteId { get; private set; }
    public Guid? TransactionId { get; private set; }
    public Guid? CustomerId { get; private set; }
    public string? CustomerType { get; private set; }

    public long Amount { get; private set; }          // kuruş
    public string Currency { get; private set; } = "TRY";
    public string Status { get; private set; } = "pending";

    private PurchaseRate() { }

    public static PurchaseRate Create(
        long amount, string currency, Guid? orderId = null, Guid? payloadId = null,
        Guid? serviceQuoteId = null, Guid? customerId = null, string? customerType = null) =>
        new()
        {
            PublicId = PublicIdGenerator.New("purchase"),
            Amount = amount,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            OrderId = orderId,
            PayloadId = payloadId,
            ServiceQuoteId = serviceQuoteId,
            CustomerId = customerId,
            CustomerType = customerType?.Trim().ToLowerInvariant(),
            Status = "pending",
        };

    public void SetStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        Status = status.Trim().ToLowerInvariant();
    }

    public void AttachTransaction(Guid transactionId) => TransactionId = transactionId;
}
