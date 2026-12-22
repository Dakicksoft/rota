using System.Linq.Expressions;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Manifests;

public sealed record ManifestDto(
    Guid Id, string PublicId, Guid? DriverId, Guid? VehicleId, string Status, int StopCount,
    double? TotalDistanceMeters, double? TotalDurationSeconds,
    DateTime? ScheduledDate, DateTime? StartedAt, DateTime? CompletedAt, DateTime? Created)
{
    /// <summary>Yükleme durumu; seferin yükleme planı yoksa null.</summary>
    public LoadPlans.ManifestLoadingDto? Loading { get; init; }
}

/// <summary>Seferin bir durağı.</summary>
/// <param name="Longitude">Durak konumu — harita çizimi ve navigasyon buradan beslenir; adresi
/// koordinatsız girilmiş durakta boş kalır.</param>
public sealed record ManifestStopDto(
    Guid Id, int Sequence, Guid? OrderId, Guid? PlaceId, string Status,
    DateTime? EstimatedArrival, DateTime? ActualArrival, double? DistanceFromPrevMeters,
    string StopType, string? PlaceName, double? Longitude, double? Latitude);

public sealed record ManifestDetailDto(ManifestDto Manifest, IReadOnlyList<ManifestStopDto> Stops);

internal static class ManifestProjections
{
    public static readonly Expression<Func<Manifest, ManifestDto>> ToDto = m => new ManifestDto(
        m.Id, m.PublicId, m.DriverId, m.VehicleId, m.Status, m.StopCount,
        m.TotalDistanceMeters, m.TotalDurationSeconds, m.ScheduledDate, m.StartedAt, m.CompletedAt, m.Created);
}
