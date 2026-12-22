using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;

namespace Rota.Application.Features.Contacts.UpdateContact;

/// <summary>
/// Kişi künyesini günceller.
///
/// <para>Tip (müşteri / ilgili kişi) ayrı uçta: bir kişiyi müşteriye çevirmek cari hesap,
/// fiyat listesi ve fatura akışını etkileyen bir karar. Künye formuna konsaydı adı düzelten
/// kullanıcı farkında olmadan tipi de değiştirebilirdi.</para>
///
/// <para>Vergi kimliği ve cari risk ayarları da burada değil — ikisinin de kendi uçları ve
/// kendi doğrulama kuralları var.</para>
/// </summary>
public sealed record UpdateContactCommand(
    Guid Id, string Name, string? Title, string? Email, string? Phone, Guid? PlaceId, string? Notes)
    : IRequest<bool>, IRequiresValidation;

public sealed class UpdateContactValidator : AbstractValidator<UpdateContactCommand>
{
    public UpdateContactValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().WithMessage("Ad zorunludur.").MaximumLength(256);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email))
            .WithMessage("Geçerli bir e-posta girin.");
    }
}

internal sealed class UpdateContactHandler(IApplicationDbContext db) : IRequestHandler<UpdateContactCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateContactCommand request, CancellationToken cancellationToken)
    {
        var contact = await db.Contacts.FirstOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (contact is null) return false;

        contact.Update(
            request.Name, request.Title, request.Email, request.Phone, request.PlaceId, request.Notes);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
