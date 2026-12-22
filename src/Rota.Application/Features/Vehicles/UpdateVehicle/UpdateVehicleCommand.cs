using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;

namespace Rota.Application.Features.Vehicles.UpdateVehicle;

/// <summary>
/// Aracın künye bilgilerini günceller.
///
/// <para>Kasa ölçüsü ve ekipman ayrı uçlarda (<c>PUT /{id}/cargo-body</c>): onlar yük
/// planlamasının girdisi ve kendi ön ayar listeleri var. Durum da burada değil — operasyon
/// akışı yazıyor, künye formunu kaydeden kullanıcı farkında olmadan aracı görevden
/// almamalı.</para>
/// </summary>
public sealed record UpdateVehicleCommand(
    Guid Id, string Name, string? PlateNumber, string? Make, string? Model,
    int? Year, string? Vin, Guid? VendorId) : IRequest<bool>, IRequiresValidation;

public sealed class UpdateVehicleValidator : AbstractValidator<UpdateVehicleCommand>
{
    public UpdateVehicleValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().WithMessage("Araç adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.PlateNumber).MaximumLength(32);

        // Üst sınır "gelecek model yılı" değil kabaca bir akıl süzgeci: 2027 model bir aracın
        // 2026'da kaydı açılabiliyor, ama 20260 bariz yazım hatası.
        RuleFor(x => x.Year).InclusiveBetween(1900, 2100)
            .When(x => x.Year.HasValue)
            .WithMessage("Model yılı 1900-2100 aralığında olmalı.");
    }
}

internal sealed class UpdateVehicleHandler(IApplicationDbContext db) : IRequestHandler<UpdateVehicleCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateVehicleCommand request, CancellationToken cancellationToken)
    {
        var vehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.Id == request.Id, cancellationToken);
        if (vehicle is null) return false;

        vehicle.Update(
            request.Name, request.PlateNumber, request.Make, request.Model,
            request.Year, request.Vin, request.VendorId);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
