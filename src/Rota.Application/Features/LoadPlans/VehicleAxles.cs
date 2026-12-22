using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;

namespace Rota.Application.Features.LoadPlans;

/// <summary>Aracın aks ayarları; <paramref name="Preset"/> gövde tipinin tipik geometrisidir.</summary>
public sealed record VehicleAxlesDto(
    Guid VehicleId, CargoBodyType? BodyType, int BayLengthMm,
    int? MaxFrontAxleLoadKg, int? MaxRearAxleLoadKg, AxleProfile? Profile, AxleProfile? Preset);

public sealed record GetVehicleAxlesQuery(Guid VehicleId) : IRequest<VehicleAxlesDto?>;

internal sealed class GetVehicleAxlesHandler(IApplicationDbContext db)
    : IRequestHandler<GetVehicleAxlesQuery, VehicleAxlesDto?>
{
    public async ValueTask<VehicleAxlesDto?> Handle(GetVehicleAxlesQuery request, CancellationToken cancellationToken)
    {
        var vehicle = await db.Vehicles.AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == request.VehicleId, cancellationToken);

        return vehicle?.CargoBay is not { } bay
            ? null
            : new VehicleAxlesDto(vehicle.Id, vehicle.BodyType, bay.LengthMm,
                vehicle.MaxFrontAxleLoadKg, vehicle.MaxRearAxleLoadKg, vehicle.AxleProfile,
                vehicle.BodyType is { } type ? CargoBodyPresets.Find(type)?.Axles : null);
    }
}

/// <summary>Aks geometrisini, bölgelerini ve yük sınırlarını yazar; profil null ise basit modele döner.</summary>
public sealed record SetVehicleAxlesCommand(
    Guid VehicleId, int? MaxFrontAxleLoadKg, int? MaxRearAxleLoadKg, AxleProfile? Profile)
    : IRequest<VehicleAxlesResult>;

/// <summary>Aks bilgisini kaydetme sonucu.</summary>
/// <param name="Error">Null ise kaydedildi.</param>
public sealed record VehicleAxlesResult(bool Found, string? Error = null);

internal sealed class SetVehicleAxlesHandler(IApplicationDbContext db)
    : IRequestHandler<SetVehicleAxlesCommand, VehicleAxlesResult>
{
    public async ValueTask<VehicleAxlesResult> Handle(SetVehicleAxlesCommand request, CancellationToken cancellationToken)
    {
        var vehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.Id == request.VehicleId, cancellationToken);
        if (vehicle is null) return new(false);
        if (vehicle.CargoBay is not { } bay) return new(true, "Önce aracın kasa ölçüsünü girin.");

        if (request.MaxFrontAxleLoadKg is <= 0 || request.MaxRearAxleLoadKg is <= 0)
            return new(true, "Aks yükü sınırları sıfırdan büyük olmalıdır.");
        if (request.Profile?.Validate(bay.LengthMm) is { } error) return new(true, error);

        vehicle.SetAxles(request.MaxFrontAxleLoadKg, request.MaxRearAxleLoadKg, request.Profile);
        await db.SaveChangesAsync(cancellationToken);
        return new(true);
    }
}
