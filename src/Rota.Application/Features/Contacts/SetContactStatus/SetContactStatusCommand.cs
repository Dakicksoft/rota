using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;

namespace Rota.Application.Features.Contacts.SetContactStatus;

/// <summary>
/// Kişiyi pasife alır ya da yeniden açar.
///
/// <para>Geçmişi olan kişi silinemiyor (bkz. <c>DeleteContactHandler</c>); "artık bu
/// müşteriyle çalışmıyoruz" demenin yolu bu. Pasif kişi listelerde kalıyor ama seçim
/// kutularında önerilmiyor — faturaları ve siparişleri de adıyla görünmeye devam ediyor.</para>
/// </summary>
public sealed record SetContactStatusCommand(Guid Id, string Status) : IRequest<bool>, IRequiresValidation;

public sealed class SetContactStatusValidator : AbstractValidator<SetContactStatusCommand>
{
    private static readonly string[] Allowed = ["active", "inactive"];

    public SetContactStatusValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Status)
            .Must(s => Allowed.Contains(s?.Trim().ToLowerInvariant()))
            .WithMessage($"Geçersiz durum. Beklenen: {string.Join(", ", Allowed)}.");
    }
}

internal sealed class SetContactStatusHandler(IApplicationDbContext db)
    : IRequestHandler<SetContactStatusCommand, bool>
{
    public async ValueTask<bool> Handle(SetContactStatusCommand request, CancellationToken cancellationToken)
    {
        var contact = await db.Contacts.FirstOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (contact is null) return false;

        contact.SetStatus(request.Status);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
