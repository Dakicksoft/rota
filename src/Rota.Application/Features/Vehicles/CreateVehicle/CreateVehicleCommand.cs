using FluentValidation;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Vehicles.CreateVehicle;

/// <summary>Yeni araç oluşturur. CompanyId, kayıt sırasında TenantInterceptor ile otomatik atanır.</summary>
public sealed record CreateVehicleCommand(
    string Name, string? PlateNumber, string? Make = null, string? Model = null,
    int? Year = null, string? Vin = null, Guid? VendorId = null) : IRequest<Guid>, IRequiresValidation;

public sealed class CreateVehicleValidator : AbstractValidator<CreateVehicleCommand>
{
    public CreateVehicleValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Araç adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.PlateNumber).MaximumLength(32);
        RuleFor(x => x.Make).MaximumLength(128);
        RuleFor(x => x.Model).MaximumLength(128);
        RuleFor(x => x.Vin).MaximumLength(64);
        RuleFor(x => x.Year!.Value).InclusiveBetween(1900, 2100).When(x => x.Year.HasValue);
    }
}

internal sealed class CreateVehicleHandler(IApplicationDbContext db) : IRequestHandler<CreateVehicleCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateVehicleCommand request, CancellationToken cancellationToken)
    {
        var vehicle = Vehicle.Create(
            request.Name, request.PlateNumber, request.Make, request.Model, request.Year, request.Vin, request.VendorId);
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync(cancellationToken);
        return vehicle.Id;
    }
}
