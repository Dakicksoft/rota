using System.Linq.Expressions;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Places;

public sealed record PlaceDto(
    Guid Id, string PublicId, string Name,
    string? Street1, string? Street2, string? Neighborhood, string? District, string? City, string? Province,
    string? PostalCode, string? Building, string? Country, string? SecurityAccessCode, string? Phone, string? Type,
    double? Longitude, double? Latitude, DateTime? Created);

/// <summary>Place → PlaceDto projeksiyonu (list + get-by-id sorguları paylaşır).</summary>
internal static class PlaceProjections
{
    public static readonly Expression<Func<Place, PlaceDto>> ToDto = p => new PlaceDto(
        p.Id, p.PublicId, p.Name,
        p.Street1, p.Street2, p.Neighborhood, p.District, p.City, p.Province,
        p.PostalCode, p.Building, p.Country, p.SecurityAccessCode, p.Phone, p.Type,
        p.Location != null ? p.Location.X : (double?)null,
        p.Location != null ? p.Location.Y : (double?)null,
        p.Created);
}
