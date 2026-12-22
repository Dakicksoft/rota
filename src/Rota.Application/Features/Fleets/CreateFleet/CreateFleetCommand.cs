using FluentValidation;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Fleets.CreateFleet;

/// <summary>Filo oluşturur. CompanyId otomatik atanır.</summary>
public sealed record CreateFleetCommand(
    string Name, string? Task, string? Color, Guid? ServiceAreaId, Guid? ZoneId, Guid? VendorId, Guid? ParentFleetId)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateFleetValidator : AbstractValidator<CreateFleetCommand>
{
    public CreateFleetValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Filo adı zorunludur.").MaximumLength(256);
    }
}

internal sealed class CreateFleetHandler(IApplicationDbContext db) : IRequestHandler<CreateFleetCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateFleetCommand request, CancellationToken cancellationToken)
    {
        var fleet = Fleet.Create(
            request.Name, request.Task, request.Color, request.ServiceAreaId, request.ZoneId, request.VendorId, request.ParentFleetId);
        db.Fleets.Add(fleet);
        await db.SaveChangesAsync(cancellationToken);
        return fleet.Id;
    }
}
