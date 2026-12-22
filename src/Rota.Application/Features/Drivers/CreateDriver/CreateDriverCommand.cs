using FluentValidation;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Drivers.CreateDriver;

/// <summary>Sürücü oluşturur. CompanyId otomatik atanır.</summary>
public sealed record CreateDriverCommand(
    string Name, string? Phone, string? Email, string? DriversLicenseNumber, Guid? VehicleId, Guid? VendorId)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateDriverValidator : AbstractValidator<CreateDriverCommand>
{
    public CreateDriverValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Sürücü adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
    }
}

internal sealed class CreateDriverHandler(IApplicationDbContext db) : IRequestHandler<CreateDriverCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateDriverCommand request, CancellationToken cancellationToken)
    {
        var driver = Driver.Create(
            request.Name, request.Phone, request.Email, request.DriversLicenseNumber, request.VehicleId, request.VendorId);
        db.Drivers.Add(driver);
        await db.SaveChangesAsync(cancellationToken);
        return driver.Id;
    }
}
