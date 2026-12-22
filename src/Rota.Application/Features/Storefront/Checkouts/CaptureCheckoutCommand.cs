using System.Text.Json;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Commerce;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Flow;

namespace Rota.Application.Features.Storefront.Checkouts;

/// <summary>
/// Ödemeyi yakalar ve mağaza siparişini Fleet-Ops'a devreder (Fleetbase <c>checkouts/capture</c>).
/// Storefront'un çekirdek işlemi: sepet anlık görüntüsünden <see cref="Payload"/> + ürün başına
/// <see cref="Parcel"/> + <see cref="Order"/> (<c>type=storefront</c>) + takip zinciri kurulur;
/// teslimat teklifi satın alınır. <see cref="Checkout.Capture"/> idempotenttir — aynı checkout
/// ikinci kez yakalanamaz, dolayısıyla çift sipariş oluşmaz.
/// </summary>
public sealed record CaptureCheckoutCommand(
    string Token,
    IReadOnlyDictionary<string, string>? PaymentCallback = null,
    bool AutoDispatch = false)
    : IRequest<CaptureCheckoutResult>;

public sealed record CaptureCheckoutResult(
    bool Success,
    Guid? OrderId = null,
    string? OrderPublicId = null,
    string? TrackingCode = null,
    string? ErrorMessage = null)
{
    public static CaptureCheckoutResult Failure(string message) => new(false, ErrorMessage: message);
}

internal sealed class CaptureCheckoutHandler(
    IApplicationDbContext db,
    IDateTime dateTime,
    IPaymentGatewayResolver gatewayResolver,
    IRealtimeNotifier realtime,
    ILedgerService ledger,
    ICurrentUserAccessor currentUser)
    : IRequestHandler<CaptureCheckoutCommand, CaptureCheckoutResult>
{
    public async ValueTask<CaptureCheckoutResult> Handle(CaptureCheckoutCommand request, CancellationToken cancellationToken)
    {
        var checkout = await db.Checkouts.FirstOrDefaultAsync(c => c.Token == request.Token, cancellationToken);
        if (checkout is null) return CaptureCheckoutResult.Failure("Ödeme oturumu bulunamadı.");

        // Zaten yakalanmışsa mevcut siparişi döndür — istemcinin tekrar denemesi zararsız olsun.
        if (checkout.Captured)
        {
            var existing = await db.Orders.AsNoTracking()
                .Where(o => o.Id == checkout.OrderId)
                .Select(o => new { o.Id, o.PublicId })
                .FirstOrDefaultAsync(cancellationToken);

            return existing is null
                ? CaptureCheckoutResult.Failure("Ödeme yakalandı ancak sipariş bulunamadı.")
                : new CaptureCheckoutResult(true, existing.Id, existing.PublicId);
        }

        // ── Ödeme doğrulaması (kapıda ödeme dışındaki geçitlerde sağlayıcı imzası kontrol edilir)
        var gateway = checkout.GatewayId is { } gatewayId
            ? await db.Gateways.AsNoTracking().FirstOrDefaultAsync(g => g.Id == gatewayId, cancellationToken)
            : null;

        if (gateway is not null && gateway.Type != GatewayType.Cash)
        {
            var provider = gatewayResolver.Resolve(gateway.Type);
            if (provider is null) return CaptureCheckoutResult.Failure("Ödeme sağlayıcısı kullanılamıyor.");

            var verification = await provider.VerifyAsync(
                request.PaymentCallback ?? new Dictionary<string, string>(),
                gateway.Config, gateway.Sandbox, cancellationToken);

            if (!verification.Success)
            {
                checkout.Fail(verification.ErrorMessage);
                await db.SaveChangesAsync(cancellationToken);
                return CaptureCheckoutResult.Failure(verification.ErrorMessage ?? "Ödeme doğrulanamadı.");
            }
        }

        var items = CartItemsSerializer.Deserialize(checkout.CartState);
        if (items.Count == 0) return CaptureCheckoutResult.Failure("Ödeme oturumunda sepet içeriği yok.");

        // ── Alım noktası: siparişin toplanacağı mağaza şubesinin adresi
        var pickupPlaceId = await ResolvePickupPlaceAsync(checkout, items, cancellationToken);

        // ── Sipariş akışı: mağazanın OrderConfig'i, yoksa storefront varsayılanı
        var orderConfigId = await ResolveOrderConfigAsync(checkout.StoreId, cancellationToken);

        // Kapıda ödemede tahsil edilecek tutar Payload'a yazılır — sürücü teslimde bunu tahsil eder.
        var payload = Payload.Create(
            pickupPlaceId, checkout.DropoffPlaceId, null, "storefront",
            checkout.IsCod ? checkout.Amount : null,
            checkout.IsCod ? checkout.Currency : null,
            null,
            checkout.IsCod ? "cash" : "prepaid");

        var order = Order.Create(
            payload.Id, "storefront", orderConfigId,
            checkout.CustomerId, checkout.CustomerId is null ? null : "contact",
            podRequired: true, podMethod: "signature",
            notes: BuildOrderNotes(checkout));

        var tracking = TrackingNumber.Create(order.Id, "order");
        order.SetTrackingNumber(tracking.Id);

        db.Payloads.Add(payload);
        db.Orders.Add(order);
        db.TrackingNumbers.Add(tracking);

        // Her sepet satırı bir koli olur — teslimat tarafı ne taşıdığını bilir.
        foreach (var item in items)
            db.Parcels.Add(Parcel.Create(
                payload.Id, item.Name, "storefront-product", item.Description,
                item.Weight, item.WeightUnit, declaredValue: item.Subtotal, currency: checkout.Currency));

        // Duraklar: şubeden alım → müşteriye teslim (şubeden teslim alma siparişinde tek durak).
        var sequence = 1;
        if (pickupPlaceId is { } pickup)
            db.Waypoints.Add(Waypoint.Create(payload.Id, pickup, sequence++, "pickup", podRequired: false));

        if (!checkout.IsPickup && checkout.DropoffPlaceId is { } dropoff)
            db.Waypoints.Add(Waypoint.Create(
                payload.Id, dropoff, sequence, "dropoff", podRequired: true, podMethod: "signature"));

        db.TrackingStatuses.Add(TrackingStatus.Create(
            tracking.Id, "Sipariş alındı", "CREATED", "Mağaza siparişi oluşturuldu."));

        // Teslimat teklifi satın alınır — fiyat siparişe kilitlenir.
        if (checkout.ServiceQuoteId is { } quoteId)
        {
            var quote = await db.ServiceQuotes.FirstOrDefaultAsync(q => q.Id == quoteId, cancellationToken);
            if (quote is not null)
            {
                quote.AttachPayload(payload.Id);
                db.PurchaseRates.Add(PurchaseRate.Create(
                    quote.Amount, quote.Currency, order.Id, payload.Id, quoteId,
                    checkout.CustomerId, checkout.CustomerId is null ? null : "contact"));
            }
        }

        checkout.Capture(order.Id, dateTime.Now);
        await RecordSaleJournalAsync(checkout, order, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        // Sepet artık siparişe dönüştü — müşteri temiz bir sepetle devam etsin.
        var cart = await db.Carts.FirstOrDefaultAsync(c => c.Id == checkout.CartId, cancellationToken);
        if (cart is not null)
        {
            cart.Empty();
            cart.LinkCheckout(null);
            await db.SaveChangesAsync(cancellationToken);
        }

        await NotifyAsync(order, cancellationToken);

        return new CaptureCheckoutResult(true, order.Id, order.PublicId, tracking.Code);
    }

    private async Task<Guid?> ResolvePickupPlaceAsync(
        Checkout checkout, IReadOnlyList<CartLineItem> items, CancellationToken cancellationToken)
    {
        var storeLocationId = items.FirstOrDefault(i => i.StoreLocationId.HasValue)?.StoreLocationId
            ?? await db.StoreLocations.AsNoTracking()
                .Where(l => l.StoreId == checkout.StoreId).Select(l => (Guid?)l.Id)
                .FirstOrDefaultAsync(cancellationToken);

        if (storeLocationId is null) return null;

        return await db.StoreLocations.AsNoTracking()
            .Where(l => l.Id == storeLocationId).Select(l => (Guid?)l.PlaceId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Mağazanın sipariş akışını bulur. Mağazaya atanmış yoksa <c>storefront</c> anahtarlı ortak
    /// yapılandırma aranır; o da yoksa akış kaydı oluşturulur (ilk mağaza siparişinde kendiliğinden).
    /// </summary>
    private async Task<Guid?> ResolveOrderConfigAsync(Guid storeId, CancellationToken cancellationToken)
    {
        var storeConfigId = await db.Stores.AsNoTracking()
            .Where(s => s.Id == storeId).Select(s => s.OrderConfigId)
            .FirstOrDefaultAsync(cancellationToken);

        if (storeConfigId is not null) return storeConfigId;

        var existing = await db.OrderConfigs.AsNoTracking()
            .Where(c => c.Key == "storefront").Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (existing is not null) return existing;

        var config = OrderConfig.Create(
            "Mağaza Siparişi", "storefront", flow: OrderFlow.StorefrontJson(), coreService: false);
        db.OrderConfigs.Add(config);
        return config.Id;
    }

    /// <summary>
    /// Mağaza satışını muhasebeleştirir: <b>borç 120 Alıcılar (kapıda ödeme) veya 100 Kasa
    /// (ön ödemeli) / alacak 600 Yurt İçi Satışlar</b>. Kapıda ödemede para henüz tahsil
    /// edilmediğinden alacak doğar; ön ödemede tutar kasaya girmiştir.
    ///
    /// <para>Aynı checkout için ikinci kez kayıt yazılmaz (capture idempotent olsa da, kaynak
    /// parmak izi ayrıca kontrol edilir).</para>
    /// </summary>
    private async Task RecordSaleJournalAsync(Checkout checkout, Order order, CancellationToken cancellationToken)
    {
        if (checkout.Amount <= 0) return;

        var alreadyPosted = await db.LedgerJournals
            .AnyAsync(j => j.SourceType == "checkout" && j.SourceId == checkout.Id, cancellationToken);
        if (alreadyPosted) return;

        var debitAccount = checkout.IsCod ? ChartOfAccounts.AccountsReceivable : ChartOfAccounts.Cash;

        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            debitAccount, ChartOfAccounts.DomesticSales, checkout.Amount,
            $"Mağaza satışı — sipariş {order.PublicId}", JournalEntryType.StorefrontSale,
            DateOnly.FromDateTime(dateTime.Now), checkout.Currency, order.PublicId,
            checkout.Id, "checkout"), cancellationToken);
    }

    private static string BuildOrderNotes(Checkout checkout)
    {
        var parts = new List<string> { $"Mağaza siparişi ({checkout.PublicId})" };
        if (checkout.IsPickup) parts.Add("şubeden teslim alma");
        if (checkout.IsCod) parts.Add("kapıda ödeme");
        if (checkout.Tip > 0) parts.Add($"bahşiş {checkout.Tip / 100m:0.00} {checkout.Currency}");
        return string.Join(" · ", parts);
    }

    private async Task NotifyAsync(Order order, CancellationToken cancellationToken)
    {
        if (currentUser.CompanyId is not { } companyId) return;

        await realtime.OrderActivityChangedAsync(
            companyId,
            new OrderActivityEvent(order.Id, "Sipariş alındı", order.Status, null, dateTime.Now),
            cancellationToken);
    }
}
