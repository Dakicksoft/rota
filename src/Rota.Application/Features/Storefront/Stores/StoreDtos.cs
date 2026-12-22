using System.Linq.Expressions;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Storefront.Stores;

public sealed record StoreDto(
    Guid Id, string PublicId, string Key, string Name, string? Description, string Slug,
    string? Host, bool Online, string Currency, string TimeZoneId, string? PodMethod,
    Guid? OrderConfigId, string? Options, DateTime? Created);

public sealed record StoreLocationDto(
    Guid Id, string PublicId, Guid StoreId, Guid PlaceId, string Name,
    string? PlaceName, double? Longitude, double? Latitude);

public sealed record StoreHourDto(Guid Id, Guid StoreLocationId, DayOfWeek DayOfWeek, TimeOnly Start, TimeOnly End);

/// <summary>Mağaza detayı — şubeleri ve çalışma saatleriyle birlikte.</summary>
public sealed record StoreDetailDto(
    StoreDto Store, IReadOnlyList<StoreLocationDto> Locations, IReadOnlyList<StoreHourDto> Hours);

internal static class StoreProjections
{
    public static readonly Expression<Func<Store, StoreDto>> ToDto = s => new StoreDto(
        s.Id, s.PublicId, s.Key, s.Name, s.Description, s.Slug, s.Host, s.Online, s.Currency,
        s.TimeZoneId, s.PodMethod, s.OrderConfigId, s.Options, s.Created);

    public static readonly Expression<Func<StoreHour, StoreHourDto>> HourToDto = h => new StoreHourDto(
        h.Id, h.StoreLocationId, h.DayOfWeek, h.Start, h.End);
}
