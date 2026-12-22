using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;

namespace Rota.Application.Features.Fleets.SetFleetStatus;

/// <summary>Filoyu pasife alır ya da yeniden açar.</summary>
public sealed record SetFleetStatusCommand(Guid Id, string Status) : IRequest<bool>, IRequiresValidation;

public sealed class SetFleetStatusValidator : AbstractValidator<SetFleetStatusCommand>
{
    /// <summary>StatusLabels.Fleet ile aynı küme.</summary>
    private static readonly string[] Allowed = ["active", "inactive"];

    public SetFleetStatusValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Status)
            .Must(s => Allowed.Contains(s?.Trim().ToLowerInvariant()))
            .WithMessage($"Geçersiz durum. Beklenen: {string.Join(", ", Allowed)}.");
    }
}

internal sealed class SetFleetStatusHandler(IApplicationDbContext db)
    : IRequestHandler<SetFleetStatusCommand, bool>
{
    public async ValueTask<bool> Handle(SetFleetStatusCommand request, CancellationToken cancellationToken)
    {
        var fleet = await db.Fleets.FirstOrDefaultAsync(f => f.Id == request.Id, cancellationToken);
        if (fleet is null) return false;

        fleet.SetStatus(request.Status);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
