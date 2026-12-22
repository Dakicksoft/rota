using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;

namespace Rota.Application.Features.Drivers.UpdateDriver;

/// <summary>
/// Sürücünün künye bilgilerini günceller.
///
/// <para>Durum (müsait/pasif…) ve konum bilinçli olarak burada değil: ikisi de operasyon
/// akışının yazdığı alanlar — durumu sevkiyat, konumu sürücü uygulaması günceller. Künye
/// düzenlemesiyle aynı uca konsaydı, formu kaydeden bir kullanıcı farkında olmadan
/// sürücüyü görevden alabilirdi.</para>
/// </summary>
public sealed record UpdateDriverCommand(
    Guid Id, string Name, string? Phone, string? Email, string? DriversLicenseNumber,
    Guid? VehicleId, Guid? VendorId) : IRequest<bool>, IRequiresValidation;

public sealed class UpdateDriverValidator : AbstractValidator<UpdateDriverCommand>
{
    public UpdateDriverValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().WithMessage("Sürücü adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
    }
}

internal sealed class UpdateDriverHandler(IApplicationDbContext db) : IRequestHandler<UpdateDriverCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateDriverCommand request, CancellationToken cancellationToken)
    {
        var driver = await db.Drivers.FirstOrDefaultAsync(d => d.Id == request.Id, cancellationToken);
        if (driver is null) return false;

        driver.Update(
            request.Name, request.Phone, request.Email, request.DriversLicenseNumber,
            request.VehicleId, request.VendorId);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
