using FluentValidation;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Contacts.CreateContact;

/// <summary>Kişi/müşteri oluşturur (müşteri için Type = "customer"). CompanyId otomatik atanır.</summary>
public sealed record CreateContactCommand(
    string Name, string? Type, string? Email, string? Phone, string? Title, Guid? PlaceId, string? Notes)
    : IRequest<Guid>, IRequiresValidation;

public sealed class CreateContactValidator : AbstractValidator<CreateContactCommand>
{
    public CreateContactValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Ad zorunludur.").MaximumLength(256);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
    }
}

internal sealed class CreateContactHandler(IApplicationDbContext db) : IRequestHandler<CreateContactCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateContactCommand request, CancellationToken cancellationToken)
    {
        var contact = Contact.Create(
            request.Name, request.Type ?? "contact", request.Email, request.Phone, request.Title, request.PlaceId, request.Notes);
        db.Contacts.Add(contact);
        await db.SaveChangesAsync(cancellationToken);
        return contact.Id;
    }
}
