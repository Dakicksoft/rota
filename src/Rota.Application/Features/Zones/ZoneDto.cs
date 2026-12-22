namespace Rota.Application.Features.Zones;

/// <summary>Bölge + geofence sınırı (<c>Border</c> = tek poligon halkası [[lng,lat]…]).</summary>
public sealed record ZoneDto(
    Guid Id, string PublicId, Guid ServiceAreaId, string Name, string? Description,
    string? Color, string? StrokeColor, string Status, double[][]? Border, DateTime? Created);
