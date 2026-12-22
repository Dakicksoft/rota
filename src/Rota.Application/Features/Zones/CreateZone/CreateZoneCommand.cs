using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Zones.CreateZone;

/// <summary>Bir hizmet alanı içinde bölge oluşturur. <c>Border</c> = tek poligon halkası; opsiyonel.</summary>
public sealed record CreateZoneCommand(
    Guid ServiceAreaId, string Name, string? Description, string? Color, string? StrokeColor, double[][]? Border)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateZoneValidator : AbstractValidator<CreateZoneCommand>
{
    public CreateZoneValidator()
    {
        RuleFor(x => x.ServiceAreaId).NotEmpty().WithMessage("Hizmet alanı zorunludur.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Bölge adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Border!)
            .Must(ring => ring.Length >= 3 && ring.All(p => p.Length >= 2))
            .When(x => x.Border is not null)
            .WithMessage("Poligon en az 3 nokta ([boylam, enlem]) içermelidir.");
    }
}

internal sealed class CreateZoneHandler(IApplicationDbContext db) : IRequestHandler<CreateZoneCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateZoneCommand request, CancellationToken cancellationToken)
    {
        // Hizmet alanı aktif şirkette var mı? (query filter şirket izolasyonunu sağlar)
        var serviceAreaExists = await db.ServiceAreas.AnyAsync(s => s.Id == request.ServiceAreaId, cancellationToken);
        if (!serviceAreaExists)
            throw new KeyNotFoundException("Belirtilen hizmet alanı bulunamadı.");

        var zone = Zone.Create(request.ServiceAreaId, request.Name, request.Description);
        zone.SetColors(request.Color, request.StrokeColor);

        if (request.Border is { Length: > 0 })
            zone.SetBorder(GeoFactory.Polygon(request.Border));

        db.Zones.Add(zone);
        await db.SaveChangesAsync(cancellationToken);
        return zone.Id;
    }
}
