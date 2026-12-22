using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;

using Rota.Domain.Packing;

using Rota.Domain.Common;

namespace Rota.Application.Features.Vehicles.GetVehicles;

public sealed record VehicleDto(
    Guid Id,
    string PublicId,
    string Name,
    string? PlateNumber,
    string? Make,
    string? Model,
    int? Year,
    string? Vin,
    Guid? VendorId,
    string Status,
    bool Online,
    double? Longitude,
    double? Latitude,
    DateTime? LocationUpdatedAt,
    // Ekipman ve soğuk zincir (Adım 7)
    EquipmentType? Equipment,
    decimal? MinTemperatureC,
    decimal? MaxTemperatureC)
{
    /// <summary>Durumun Türkçe karşılığı; ekranda ham kod gösterilmez.</summary>
    public string StatusLabel => StatusLabels.Vehicle(Status);
}

/// <summary>Aktif şirketin araçlarını sayfalı döner (şirket kapsamı global query filter ile uygulanır).</summary>
public sealed record GetVehiclesQuery(int Page = 1, int PageSize = 20) : IRequest<PaginatedResult<VehicleDto>>;

internal sealed class GetVehiclesHandler(IApplicationDbContext db) : IRequestHandler<GetVehiclesQuery, PaginatedResult<VehicleDto>>
{
    public async ValueTask<PaginatedResult<VehicleDto>> Handle(GetVehiclesQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Vehicles.AsNoTracking().OrderByDescending(v => v.Created);
        var total = await query.CountAsync(cancellationToken);

        var items = await query
            .Skip((page - 1) * size)
            .Take(size)
            .Select(v => new VehicleDto(
                v.Id,
                v.PublicId,
                v.Name,
                v.PlateNumber,
                v.Make,
                v.Model,
                v.Year,
                v.Vin,
                v.VendorId,
                v.Status.ToString(),
                v.Online,
                v.Location != null ? v.Location.X : (double?)null,
                v.Location != null ? v.Location.Y : (double?)null,
                v.LocationUpdatedAt,
                v.Equipment,
                v.MinTemperatureC,
                v.MaxTemperatureC))
            .ToListAsync(cancellationToken);

        return new PaginatedResult<VehicleDto>(items, total, page, size);
    }
}
