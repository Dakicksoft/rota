using System.Linq.Expressions;
using Rota.Domain.Entities;

using Rota.Domain.Flow;

namespace Rota.Application.Features.Orders;

public sealed record OrderDto(
    Guid Id, string PublicId, string Type, string Status,
    Guid? CustomerId, string? CustomerType, Guid? DriverAssignedId, Guid? VehicleAssignedId,
    bool Dispatched, DateTime? ScheduledAt, DateTime? Created)
{
    /// <summary>Durumun Türkçe karşılığı; ekranda ham kod gösterilmez.</summary>
    public string StatusLabel => OrderFlow.Label(Status, Type);

    public string TypeLabel => OrderFlow.TypeLabel(Type);

    /// <summary>
    /// Müşterinin adı (kişi ya da tedarikçi). Listede kimlik yerine ad gösterilsin diye
    /// sayfalama sonrasında doldurulur; müşterisi olmayan siparişte boş kalır.
    /// </summary>
    public string? CustomerName { get; init; }

    /// <summary>Alım noktası: adres adı ve ili. Satırda "Nereden → Nereye" olarak okunur.</summary>
    public string? PickupName { get; init; }

    public string? PickupCity { get; init; }

    public string? DropoffName { get; init; }

    public string? DropoffCity { get; init; }

    /// <summary>Takip numarası — operatörün müşteriyle konuştuğu numara.</summary>
    public string? TrackingCode { get; init; }
}

public sealed record PayloadDto(
    Guid Id, string PublicId, Guid? PickupId, Guid? DropoffId, Guid? ReturnId,
    string? Type, long? CodAmount, string? CodCurrency, string? PaymentMethod);

public sealed record ParcelDto(
    Guid Id, string PublicId, string Name, string? Type, double? Weight, string? WeightUnit,
    long? DeclaredValue, string? Currency, string? Sku, string? Barcode, Guid? DestinationId);

public sealed record OrderWaypointDto(
    Guid Id, string PublicId, Guid PlaceId, int Sequence, string? Type,
    DateTime? TimeWindowStart, DateTime? TimeWindowEnd, int? ServiceTime, bool PodRequired, string Status);

public sealed record OrderTrackingStatusDto(string Status, string Code, string? Details, bool Complete, DateTime? Created);

public sealed record OrderDetailDto(
    Guid Id, string PublicId, string Type, string Status,
    Guid? CustomerId, string? CustomerType, Guid? FacilitatorId, string? FacilitatorType,
    Guid? OrderConfigId, Guid? DriverAssignedId, Guid? VehicleAssignedId,
    bool Dispatched, DateTime? DispatchedAt, bool Started, DateTime? StartedAt,
    DateTime? ScheduledAt, bool PodRequired, string? PodMethod, string? Notes, DateTime? Created,
    string? TrackingCode,
    PayloadDto? Payload,
    IReadOnlyList<ParcelDto> Parcels,
    IReadOnlyList<OrderWaypointDto> Waypoints,
    IReadOnlyList<OrderTrackingStatusDto> TrackingHistory)
{
    /// <summary>
    /// Durumun Türkçe karşılığı — <see cref="OrderDto"/> ile aynı kaynaktan.
    ///
    /// <para>Detay yanıtı bu alanı taşımadığı için sipariş detayını çizen ekranın
    /// önünde iki seçenek kalıyordu: ham kodu (<c>dispatched</c>) basmak ya da
    /// karşılıkları kendi içinde yeniden yazmak. İkincisi, akış tanımı değiştiğinde
    /// listeyle detayın farklı şeyler söylemesi demekti.</para>
    /// </summary>
    public string StatusLabel => OrderFlow.Label(Status, Type);

    public string TypeLabel => OrderFlow.TypeLabel(Type);
}

internal static class OrderProjections
{
    public static readonly Expression<Func<Order, OrderDto>> ToSummary = o => new OrderDto(
        o.Id, o.PublicId, o.Type, o.Status, o.CustomerId, o.CustomerType,
        o.DriverAssignedId, o.VehicleAssignedId, o.Dispatched, o.ScheduledAt, o.Created);
}
