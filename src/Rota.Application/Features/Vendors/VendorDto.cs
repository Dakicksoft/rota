using System.Linq.Expressions;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Vendors;

public sealed record VendorDto(
    Guid Id, string PublicId, string Name, string? Type, string Status, string? Email, string? Phone,
    string? Website, string? BusinessId, Guid? PlaceId, string? Notes, DateTime? Created);

internal static class VendorProjections
{
    public static readonly Expression<Func<Vendor, VendorDto>> ToDto = v => new VendorDto(
        v.Id, v.PublicId, v.Name, v.Type, v.Status, v.Email, v.Phone, v.Website, v.BusinessId, v.PlaceId, v.Notes, v.Created);
}
