using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;

namespace Rota.Application.Features.ServiceAreas.SetServiceAreaStatus;

/// <summary>Hizmet alanını pasife alır ya da yeniden açar.</summary>
public sealed record SetServiceAreaStatusCommand(Guid Id, string Status) : IRequest<bool>, IRequiresValidation;

public sealed class SetServiceAreaStatusValidator : AbstractValidator<SetServiceAreaStatusCommand>
{
    private static readonly string[] Allowed = ["active", "inactive"];

    public SetServiceAreaStatusValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Status)
            .Must(s => Allowed.Contains(s?.Trim().ToLowerInvariant()))
            .WithMessage($"Geçersiz durum. Beklenen: {string.Join(", ", Allowed)}.");
    }
}

internal sealed class SetServiceAreaStatusHandler(IApplicationDbContext db)
    : IRequestHandler<SetServiceAreaStatusCommand, bool>
{
    public async ValueTask<bool> Handle(SetServiceAreaStatusCommand request, CancellationToken cancellationToken)
    {
        var area = await db.ServiceAreas.FirstOrDefaultAsync(a => a.Id == request.Id, cancellationToken);
        if (area is null) return false;

        area.SetStatus(request.Status);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
