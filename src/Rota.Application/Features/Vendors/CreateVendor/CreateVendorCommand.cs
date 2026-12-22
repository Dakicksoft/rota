using FluentValidation;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Vendors.CreateVendor;

/// <summary>Tedarikçi/taşıyıcı oluşturur. CompanyId otomatik atanır.</summary>
public sealed record CreateVendorCommand(
    string Name, string? Type, string? Email, string? Phone, string? Website, string? BusinessId, Guid? PlaceId, string? Notes)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateVendorValidator : AbstractValidator<CreateVendorCommand>
{
    public CreateVendorValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Ad zorunludur.").MaximumLength(256);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.BusinessId!)
            .Must(TurkishIdentifiers.IsValidVkn)
            .When(x => !string.IsNullOrWhiteSpace(x.BusinessId))
            .WithMessage("Geçersiz VKN.");
    }
}

internal sealed class CreateVendorHandler(IApplicationDbContext db) : IRequestHandler<CreateVendorCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateVendorCommand request, CancellationToken cancellationToken)
    {
        var vendor = Vendor.Create(
            request.Name, request.Type, request.Email, request.Phone, request.Website, request.BusinessId, request.PlaceId, request.Notes);
        db.Vendors.Add(vendor);
        await db.SaveChangesAsync(cancellationToken);
        return vendor.Id;
    }
}
