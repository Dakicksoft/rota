using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Application.Features.ServiceQuotes;
using Rota.Application.Pipeline;
using Rota.Domain.Commerce;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.Storefront.Checkouts;

/// <summary>
/// Ödeme oturumunu başlatır (Fleetbase <c>checkouts/before</c>). Tutarı sunucuda hesaplar
/// (sepet + teslimat teklifi + bahşiş), teslimat teklifini kalıcılaştırır, checkout kaydını açar
/// ve seçilen geçitle ödemeyi başlatır. Sipariş <b>burada üretilmez</b> — o adım capture'dadır.
/// </summary>
public sealed record BeginCheckoutCommand(
    Guid CartId,
    Guid? GatewayId = null,
    Guid? DropoffPlaceId = null,
    Guid? CustomerId = null,
    bool IsPickup = false,
    long Tip = 0,
    Guid? ServiceRateId = null,
    Guid? StoreLocationId = null,
    string? OptionsJson = null,
    string? BuyerName = null,
    string? BuyerEmail = null,
    string? BuyerPhone = null)
    : IRequest<CheckoutSessionResult>, IRequiresValidation;

/// <summary>
/// Ödeme oturumu sonucu. <see cref="RequiresPayment"/> false ise (kapıda ödeme) istemci doğrudan
/// capture çağırabilir; aksi hâlde önce <see cref="RedirectUrl"/>/<see cref="HtmlContent"/> ile
/// sağlayıcının 3DS akışı tamamlanmalıdır.
/// </summary>
public sealed record CheckoutSessionResult(
    bool Success,
    Guid? CheckoutId = null,
    string? Token = null,
    long Subtotal = 0,
    long DeliveryFee = 0,
    long Tip = 0,
    long Total = 0,
    string Currency = "TRY",
    bool RequiresPayment = false,
    string? RedirectUrl = null,
    string? HtmlContent = null,
    string? ErrorMessage = null)
{
    public static CheckoutSessionResult Failure(string message) => new(false, ErrorMessage: message);
}

public sealed class BeginCheckoutValidator : AbstractValidator<BeginCheckoutCommand>
{
    public BeginCheckoutValidator()
    {
        RuleFor(x => x.CartId).NotEmpty().WithMessage("Sepet zorunludur.");
        RuleFor(x => x.Tip).GreaterThanOrEqualTo(0).WithMessage("Bahşiş negatif olamaz.");
        RuleFor(x => x.DropoffPlaceId).NotEmpty()
            .When(x => !x.IsPickup)
            .WithMessage("Teslimat adresi zorunludur (şubeden teslim alma seçilmediyse).");
    }
}

internal sealed class BeginCheckoutHandler(
    IApplicationDbContext db,
    IDateTime dateTime,
    IPaymentGatewayResolver gatewayResolver)
    : IRequestHandler<BeginCheckoutCommand, CheckoutSessionResult>
{
    public async ValueTask<CheckoutSessionResult> Handle(BeginCheckoutCommand request, CancellationToken cancellationToken)
    {
        var cart = await db.Carts.FirstOrDefaultAsync(c => c.Id == request.CartId, cancellationToken);
        if (cart is null) return CheckoutSessionResult.Failure("Sepet bulunamadı.");

        var items = cart.GetItems();
        if (items.Count == 0) return CheckoutSessionResult.Failure("Sepet boş.");

        var storeId = items[0].StoreId;

        // ── Teslimat ücreti: teslim alma değilse tarifeden hesaplanır ve teklif kalıcılaştırılır.
        long deliveryFee = 0;
        Guid? serviceQuoteId = null;

        if (!request.IsPickup)
        {
            var quote = await BuildDeliveryQuoteAsync(request, cart, items, storeId, cancellationToken);
            if (quote is null)
                return CheckoutSessionResult.Failure("Teslimat ücreti hesaplanamadı (adres, şube veya tarife eksik).");

            deliveryFee = quote.Value.Fee;
            serviceQuoteId = quote.Value.QuoteId;
        }

        var gateway = request.GatewayId is { } gatewayId
            ? await db.Gateways.FirstOrDefaultAsync(g => g.Id == gatewayId && g.IsActive, cancellationToken)
            : await db.Gateways.FirstOrDefaultAsync(g => g.StoreId == storeId && g.IsActive, cancellationToken);

        if (gateway is null) return CheckoutSessionResult.Failure("Aktif ödeme geçidi bulunamadı.");

        var isCod = gateway.Type == GatewayType.Cash;

        var checkout = Checkout.Create(
            cart.Id, storeId, cart.Subtotal, deliveryFee, request.Tip, cart.Currency,
            gateway.Id, serviceQuoteId, request.CustomerId ?? cart.CustomerId, request.DropoffPlaceId,
            isCod, request.IsPickup,
            // Sepet anlık görüntüsü: sepet sonradan değişse bile siparişin ne sattığı kayıtlı kalır.
            CartItemsSerializer.Serialize(items), request.OptionsJson);

        db.Checkouts.Add(checkout);
        cart.LinkCheckout(checkout.Id);
        await db.SaveChangesAsync(cancellationToken);

        // ── Ödemeyi başlat
        var provider = gatewayResolver.Resolve(gateway.Type);
        if (provider is null)
        {
            checkout.Fail($"'{gateway.Type}' için ödeme sağlayıcısı kayıtlı değil.");
            await db.SaveChangesAsync(cancellationToken);
            return CheckoutSessionResult.Failure("Ödeme sağlayıcısı kullanılamıyor.");
        }

        var initiation = await provider.InitiateAsync(
            new PaymentRequest(
                checkout.Id, checkout.Token, checkout.Amount, checkout.Currency,
                request.BuyerName, request.BuyerEmail, request.BuyerPhone,
                CallbackUrl: gateway.CallbackUrl,
                Items: items.Select(i => new PaymentBasketItem(i.Id, i.Name, i.Subtotal)).ToList()),
            gateway.Config, gateway.Sandbox, cancellationToken);

        if (!initiation.Success)
        {
            checkout.Fail(initiation.ErrorMessage);
            await db.SaveChangesAsync(cancellationToken);
            return CheckoutSessionResult.Failure(initiation.ErrorMessage ?? "Ödeme başlatılamadı.");
        }

        if (!initiation.IsImmediatelyApproved)
            checkout.MarkAwaitingPayment(initiation.Reference);

        await db.SaveChangesAsync(cancellationToken);

        return new CheckoutSessionResult(
            Success: true,
            CheckoutId: checkout.Id,
            Token: checkout.Token,
            Subtotal: checkout.Subtotal,
            DeliveryFee: checkout.DeliveryFee,
            Tip: checkout.Tip,
            Total: checkout.Amount,
            Currency: checkout.Currency,
            RequiresPayment: !initiation.IsImmediatelyApproved,
            RedirectUrl: initiation.RedirectUrl,
            HtmlContent: initiation.HtmlContent);
    }

    /// <summary>
    /// Alım şubesi ↔ teslimat adresi arasındaki mesafeden teslimat ücretini hesaplar ve
    /// <see cref="ServiceQuote"/> olarak kaydeder (capture sırasında sipariş bu teklife bağlanır).
    /// </summary>
    private async Task<(long Fee, Guid QuoteId)?> BuildDeliveryQuoteAsync(
        BeginCheckoutCommand request, Cart cart, IReadOnlyList<CartLineItem> items, Guid storeId,
        CancellationToken cancellationToken)
    {
        if (request.DropoffPlaceId is not { } dropoffId) return null;

        var dropoff = await db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == dropoffId, cancellationToken);
        if (dropoff?.Location is null) return null;

        var storeLocationId = request.StoreLocationId
            ?? items.FirstOrDefault(i => i.StoreLocationId.HasValue)?.StoreLocationId
            ?? await db.StoreLocations.AsNoTracking()
                .Where(l => l.StoreId == storeId).Select(l => (Guid?)l.Id)
                .FirstOrDefaultAsync(cancellationToken);

        if (storeLocationId is null) return null;

        var pickupPlaceId = await db.StoreLocations.AsNoTracking()
            .Where(l => l.Id == storeLocationId).Select(l => (Guid?)l.PlaceId)
            .FirstOrDefaultAsync(cancellationToken);

        var pickup = pickupPlaceId is null ? null : await db.Places.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == pickupPlaceId, cancellationToken);
        if (pickup?.Location is null) return null;

        var serviceRateId = request.ServiceRateId ?? await db.ServiceRates.AsNoTracking()
            .OrderBy(r => r.Created).Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (serviceRateId is null) return null;

        var distance = GeoDistance.Haversine(
            pickup.Location.X, pickup.Location.Y, dropoff.Location.X, dropoff.Location.Y);

        var breakdown = await QuoteCalculator.ComputeAsync(
            db, serviceRateId.Value, distance, dropCount: 1,
            items.Select(i => new QuoteParcelInput(i.Weight)).ToList(),
            codAmount: null, at: null, cancellationToken);

        if (breakdown is null) return null;

        var quote = ServiceQuote.Create(
            breakdown.Total, breakdown.Currency, serviceRateId, payloadId: null,
            expiresAt: dateTime.Now.AddHours(1));
        db.ServiceQuotes.Add(quote);

        foreach (var line in breakdown.Lines)
            db.ServiceQuoteItems.Add(ServiceQuoteItem.Create(quote.Id, line.Code, line.Details, line.Amount, line.Currency));

        return (breakdown.Total, quote.Id);
    }
}

/// <summary>Ödeme durumu sorgusu (istemci jetonla yoklar).</summary>
public sealed record GetCheckoutStatusQuery(string Token) : IRequest<CheckoutStatusDto?>;

public sealed record CheckoutStatusDto(
    Guid Id, string PublicId, string Token, CheckoutStatus Status, bool Captured,
    long Amount, string Currency, Guid? OrderId, string? FailureReason);

internal sealed class GetCheckoutStatusHandler(IApplicationDbContext db)
    : IRequestHandler<GetCheckoutStatusQuery, CheckoutStatusDto?>
{
    public async ValueTask<CheckoutStatusDto?> Handle(GetCheckoutStatusQuery request, CancellationToken cancellationToken) =>
        await db.Checkouts.AsNoTracking()
            .Where(c => c.Token == request.Token)
            .Select(c => new CheckoutStatusDto(
                c.Id, c.PublicId, c.Token, c.Status, c.Captured, c.Amount, c.Currency, c.OrderId, c.FailureReason))
            .FirstOrDefaultAsync(cancellationToken);
}
