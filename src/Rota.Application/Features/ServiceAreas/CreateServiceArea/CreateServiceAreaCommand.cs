using FluentValidation;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Application.Features.ServiceAreas.CreateServiceArea;

/// <summary>Hizmet alanı oluşturur. <c>Border</c> = poligon halkaları ([[[lng,lat]…]…]); opsiyonel.</summary>
public sealed record CreateServiceAreaCommand(
    string Name, string? Type, string? Country, Guid? ParentId, string? Color, string? StrokeColor,
    double[][][]? Border) : IRequest<Guid>, IRequiresValidation;

public sealed class CreateServiceAreaValidator : AbstractValidator<CreateServiceAreaCommand>
{
    public CreateServiceAreaValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Hizmet alanı adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Country).MaximumLength(2);
        RuleForEach(x => x.Border)
            .Must(ring => ring.Length >= 3 && ring.All(p => p.Length >= 2))
            .When(x => x.Border is not null)
            .WithMessage("Her poligon en az 3 nokta ([boylam, enlem]) içermelidir.");
    }
}

internal sealed class CreateServiceAreaHandler(IApplicationDbContext db)
    : IRequestHandler<CreateServiceAreaCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateServiceAreaCommand request, CancellationToken cancellationToken)
    {
        var serviceArea = ServiceArea.Create(request.Name, request.Type, request.Country, request.ParentId);
        serviceArea.SetColors(request.Color, request.StrokeColor);

        if (request.Border is { Length: > 0 })
            serviceArea.SetBorder(GeoFactory.MultiPolygon(request.Border));

        db.ServiceAreas.Add(serviceArea);
        await db.SaveChangesAsync(cancellationToken);
        return serviceArea.Id;
    }
}
