using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Credit;
using Rota.Application.Pipeline;
using Rota.Domain.Credit;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Orders.CreateOrder;

public sealed record PayloadInput(
    Guid? PickupId, Guid? DropoffId, Guid? ReturnId, string? Type,
    long? CodAmount, string? CodCurrency, string? PaymentMethod);

public sealed record ParcelInput(
    string Name, string? Type, string? Description, double? Weight, string? WeightUnit,
    double? Length, double? Width, double? Height, string? DimensionsUnit,
    long? DeclaredValue, string? Currency, string? Sku, string? Barcode, Guid? DestinationId);

/// <summary>Siparişle birlikte kaydedilecek harici referans (müşteri sipariş no, PO, EDI…).</summary>
public sealed record OrderReferenceInput(OrderReferenceType Type, string Value, string? Source);

public sealed record WaypointInput(
    Guid PlaceId, int Sequence, string? Type, DateTime? TimeWindowStart, DateTime? TimeWindowEnd,
    int? ServiceTime, bool PodRequired, string? PodMethod, string? Notes);

/// <summary>
/// Uçtan uca sipariş oluşturur: <see cref="Payload"/> + koliler + duraklar + takip numarası + sipariş +
/// ilk takip durumu, hepsi tek işlemde (Fleet-Ops'un çekirdek kullanım senaryosu). CompanyId
/// TenantInterceptor ile atanır; kimlikler istemci-üretimli uuidv7 olduğundan kayıt öncesi bağlanır.
/// </summary>
public sealed record CreateOrderCommand(
    string? Type, Guid? OrderConfigId,
    Guid? CustomerId, string? CustomerType, Guid? FacilitatorId, string? FacilitatorType,
    PayloadInput Payload,
    IReadOnlyList<ParcelInput>? Parcels,
    IReadOnlyList<WaypointInput>? Waypoints,
    DateTime? ScheduledAt, bool PodRequired, string? PodMethod, string? Notes,
    IReadOnlyList<OrderReferenceInput>? References = null)
    : IRequest<CreateOrderResult>, IRequiresValidation;

/// <summary>
/// <paramref name="CreditWarning"/> doluysa sipariş alındı ama müşterinin cari riski
/// dikkat gerektiriyor — operasyona gösterilmeli. Blokaj durumunda sipariş hiç
/// oluşmaz, hata döner.
/// </summary>
public sealed record CreateOrderResult(
    Guid Id, string PublicId, string TrackingCode,
    CreditDecision CreditDecision = CreditDecision.Allow, string? CreditWarning = null);

public sealed class CreateOrderValidator : AbstractValidator<CreateOrderCommand>
{
    public CreateOrderValidator()
    {
        RuleFor(x => x.Payload).NotNull().WithMessage("Yük (payload) zorunludur.");
        RuleForEach(x => x.Parcels).ChildRules(p =>
            p.RuleFor(i => i.Name).NotEmpty().WithMessage("Koli adı zorunludur.").MaximumLength(256));
        RuleForEach(x => x.Waypoints).ChildRules(w =>
            w.RuleFor(i => i.PlaceId).NotEmpty().WithMessage("Durak adresi (PlaceId) zorunludur."));
    }
}

internal sealed class CreateOrderHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<CreateOrderCommand, CreateOrderResult>
{
    public async ValueTask<CreateOrderResult> Handle(CreateOrderCommand request, CancellationToken cancellationToken)
    {
        // Cari risk kontrolü kayıt açılmadan önce: bloke müşteriye sipariş girip sonra
        // silmek hem takip numarası yakar hem operasyonu yanıltır.
        var credit = await CheckCreditAsync(request.CustomerId, cancellationToken);

        if (credit is { IsBlocked: true })
            throw new InvalidOperationException($"Sipariş alınamaz. {credit.Reason}");

        var p = request.Payload;
        var payload = Payload.Create(
            p.PickupId, p.DropoffId, p.ReturnId, p.Type, p.CodAmount, p.CodCurrency, null, p.PaymentMethod);

        var order = Order.Create(
            payload.Id, request.Type ?? "transport", request.OrderConfigId,
            request.CustomerId, request.CustomerType, request.FacilitatorId, request.FacilitatorType,
            request.ScheduledAt, request.PodRequired, request.PodMethod, request.Notes);

        var trackingNumber = TrackingNumber.Create(order.Id, "order");
        order.SetTrackingNumber(trackingNumber.Id);

        db.Payloads.Add(payload);
        db.Orders.Add(order);
        db.TrackingNumbers.Add(trackingNumber);

        if (request.Parcels is { Count: > 0 })
        {
            foreach (var i in request.Parcels)
                db.Parcels.Add(Parcel.Create(
                    payload.Id, i.Name, i.Type, i.Description, i.Weight, i.WeightUnit,
                    i.Length, i.Width, i.Height, i.DimensionsUnit, i.DeclaredValue, i.Currency,
                    i.Sku, i.Barcode, null, i.DestinationId));
        }

        if (request.Waypoints is { Count: > 0 })
        {
            foreach (var i in request.Waypoints)
                db.Waypoints.Add(Waypoint.Create(
                    payload.Id, i.PlaceId, i.Sequence, i.Type,
                    i.TimeWindowStart, i.TimeWindowEnd, i.ServiceTime, i.PodRequired, i.PodMethod, i.Notes));
        }

        // Harici referanslar sipariş açılırken gelir: müşteri entegrasyonu kendi
        // numarasını ilk istekte gönderir, sonradan eklemek için ayrı çağrı gerekmez.
        if (request.References is { Count: > 0 })
        {
            foreach (var i in request.References.Where(r => !string.IsNullOrWhiteSpace(r.Value)))
                db.OrderReferences.Add(OrderReference.Create(order.Id, i.Type, i.Value, i.Source));
        }

        db.TrackingStatuses.Add(TrackingStatus.Create(trackingNumber.Id, "Oluşturuldu", "CREATED", "Sipariş oluşturuldu."));

        await db.SaveChangesAsync(cancellationToken);

        return new CreateOrderResult(
            order.Id, order.PublicId, trackingNumber.Code,
            credit?.Decision ?? CreditDecision.Allow,
            credit is { NeedsAttention: true } ? credit.Reason : null);
    }

    /// <summary>
    /// Müşterisi olmayan sipariş (ör. iç sevkiyat) kontrolden muaftır — kontrol edilecek
    /// bir cari yok.
    /// </summary>
    private async Task<CreditCheckResult?> CheckCreditAsync(Guid? customerId, CancellationToken ct)
    {
        if (customerId is not { } id) return null;

        var contact = await db.Contacts.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new { c.CreditLimit, c.BillingStatus })
            .FirstOrDefaultAsync(ct);

        if (contact is null) return null;

        // Limit yoksa ve cari temizse sorgu yapmaya gerek yok; sipariş oluşturma sıcak yol.
        if (contact.CreditLimit is null && contact.BillingStatus == BillingStatus.Current)
            return null;

        var exposure = await CreditExposureCalculator.ForCustomerAsync(db, id, dateTime.Now, ct);
        return CreditPolicy.Evaluate(contact.CreditLimit, contact.BillingStatus, exposure);
    }
}
