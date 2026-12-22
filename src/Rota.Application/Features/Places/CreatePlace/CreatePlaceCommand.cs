using FluentValidation;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Places.CreatePlace;

/// <summary>Yeni adres/konum oluşturur. Konum (boylam+enlem) opsiyoneldir. CompanyId otomatik atanır.</summary>
public sealed record CreatePlaceCommand(
    string Name, string? Street1, string? Street2, string? Neighborhood, string? District, string? City,
    string? Province, string? PostalCode, string? Building, string? Country, string? SecurityAccessCode,
    string? Phone, string? Type, double? Longitude, double? Latitude) : IRequest<Guid>, IRequiresValidation;

public sealed class CreatePlaceValidator : AbstractValidator<CreatePlaceCommand>
{
    public CreatePlaceValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Adres adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Country).MaximumLength(2);
        RuleFor(x => x.Latitude!.Value).InclusiveBetween(-90, 90).When(x => x.Latitude.HasValue);
        RuleFor(x => x.Longitude!.Value).InclusiveBetween(-180, 180).When(x => x.Longitude.HasValue);
        RuleFor(x => x)
            .Must(x => x.Longitude.HasValue == x.Latitude.HasValue)
            .WithMessage("Konum için hem boylam hem enlem verilmelidir.");
    }
}

internal sealed class CreatePlaceHandler(IApplicationDbContext db) : IRequestHandler<CreatePlaceCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreatePlaceCommand request, CancellationToken cancellationToken)
    {
        var address = new PlaceAddress(
            request.Street1, request.Street2, request.Neighborhood, request.District, request.City,
            request.Province, request.PostalCode, request.Building, request.Country, request.SecurityAccessCode);

        var place = Place.Create(request.Name, address, request.Type, request.Phone);
        if (request.Longitude.HasValue && request.Latitude.HasValue)
            place.SetLocation(request.Longitude.Value, request.Latitude.Value);

        db.Places.Add(place);
        await db.SaveChangesAsync(cancellationToken);
        return place.Id;
    }
}
