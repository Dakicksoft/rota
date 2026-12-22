using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;

namespace Rota.Application.Features.Vendors.UpdateVendor;

/// <summary>
/// Tedarikçi künyesini günceller. Vergi kimliğinin kendi ucu var — orada VKN/TCKN
/// doğrulaması yapılıyor ve künye formuna karıştırılırsa o kural atlanır.
/// </summary>
public sealed record UpdateVendorCommand(
    Guid Id, string Name, string? Type, string? Email, string? Phone,
    string? Website, string? BusinessId, Guid? PlaceId, string? Notes)
    : IRequest<bool>, IRequiresValidation;

public sealed class UpdateVendorValidator : AbstractValidator<UpdateVendorCommand>
{
    public UpdateVendorValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().WithMessage("Tedarikçi adı zorunludur.").MaximumLength(256);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email))
            .WithMessage("Geçerli bir e-posta girin.");
    }
}

internal sealed class UpdateVendorHandler(IApplicationDbContext db) : IRequestHandler<UpdateVendorCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateVendorCommand request, CancellationToken cancellationToken)
    {
        var vendor = await db.Vendors.FirstOrDefaultAsync(v => v.Id == request.Id, cancellationToken);
        if (vendor is null) return false;

        vendor.Update(
            request.Name, request.Type, request.Email, request.Phone,
            request.Website, request.BusinessId, request.PlaceId, request.Notes);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
