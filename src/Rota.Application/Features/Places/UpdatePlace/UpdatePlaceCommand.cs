using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.ValueObjects;

namespace Rota.Application.Features.Places.UpdatePlace;

/// <summary>
/// Adresi günceller.
///
/// <para>Koordinat ayrı tutuluyor: adres metni elle yazılıyor ama koordinat coğrafi kodlama
/// ya da haritadan seçimle geliyor. Aynı isteğe konsaydı, yalnızca ilçeyi düzelten bir
/// kaydetme koordinatı da sıfırlar ve sipariş o adrese rota çizemez hâle gelirdi. Koordinat
/// yalnızca <see cref="UpdatePlaceCommand.Longitude"/> ve <c>Latitude</c> birlikte
/// verildiğinde değişiyor.</para>
/// </summary>
public sealed record UpdatePlaceCommand(
    Guid Id, string Name, string? Street1, string? Street2, string? District, string? City,
    string? Province, string? PostalCode, string? Country, string? Type, string? Phone,
    double? Longitude = null, double? Latitude = null)
    : IRequest<bool>, IRequiresValidation;

public sealed class UpdatePlaceValidator : AbstractValidator<UpdatePlaceCommand>
{
    public UpdatePlaceValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().WithMessage("Adres adı zorunludur.").MaximumLength(256);

        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180)
            .When(x => x.Longitude.HasValue).WithMessage("Boylam -180 ile 180 arasında olmalı.");
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90)
            .When(x => x.Latitude.HasValue).WithMessage("Enlem -90 ile 90 arasında olmalı.");

        // Tek başına gelen bir koordinat anlamsız; yarım koordinatla nokta konulamaz.
        RuleFor(x => x)
            .Must(x => x.Longitude.HasValue == x.Latitude.HasValue)
            .WithMessage("Boylam ve enlem birlikte verilmelidir.");
    }
}

internal sealed class UpdatePlaceHandler(IApplicationDbContext db) : IRequestHandler<UpdatePlaceCommand, bool>
{
    public async ValueTask<bool> Handle(UpdatePlaceCommand request, CancellationToken cancellationToken)
    {
        var place = await db.Places.FirstOrDefaultAsync(p => p.Id == request.Id, cancellationToken);
        if (place is null) return false;

        // Adlandırılmış argüman şart: PlaceAddress'te Street2'den sonra Neighborhood
        // geliyor, konumsal yazılsaydı ilçe mahalle alanına düşerdi.
        var address = new PlaceAddress(
            Street1: request.Street1, Street2: request.Street2, District: request.District,
            City: request.City, Province: request.Province, PostalCode: request.PostalCode,
            Country: request.Country);

        place.Update(request.Name, address, request.Type, request.Phone);

        if (request.Longitude is { } lon && request.Latitude is { } lat)
            place.SetLocation(lon, lat);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
