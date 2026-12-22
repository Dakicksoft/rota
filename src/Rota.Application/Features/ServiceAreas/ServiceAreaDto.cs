namespace Rota.Application.Features.ServiceAreas;

/// <summary>Hizmet alanı + geofence sınırı (<c>Border</c> = poligon halkaları [[[lng,lat]…]…]).</summary>
public sealed record ServiceAreaDto(
    Guid Id, string PublicId, string Name, string? Type, string? Country, Guid? ParentId,
    string? Color, string? StrokeColor, string Status, double[][][]? Border, DateTime? Created);
