using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Enums;

namespace Rota.Application.Features.Vehicles.SetVehicleStatus;

/// <summary>
/// Araç durumunu değiştirir. Filodan çıkarma da bunun bir hâli:
/// <see cref="VehicleStatus.Retired"/>.
/// </summary>
/// <remarks>
/// Durum <c>VehicleStatus</c> enum'u — sürücüdeki gibi serbest metin değil, dolayısıyla
/// ayrı bir doğrulayıcı gerekmiyor: model bağlama geçersiz değeri zaten reddediyor.
/// </remarks>
public sealed record SetVehicleStatusCommand(Guid Id, VehicleStatus Status) : IRequest<bool>;

internal sealed class SetVehicleStatusHandler(IApplicationDbContext db) : IRequestHandler<SetVehicleStatusCommand, bool>
{
    public async ValueTask<bool> Handle(SetVehicleStatusCommand request, CancellationToken cancellationToken)
    {
        var vehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.Id == request.Id, cancellationToken);
        if (vehicle is null) return false;

        vehicle.ChangeStatus(request.Status);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
