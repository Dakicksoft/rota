using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;

namespace Rota.Application.Features.Vendors.SetVendorStatus;

/// <summary>Tedarikçiyi pasife alır ya da yeniden açar.</summary>
public sealed record SetVendorStatusCommand(Guid Id, string Status) : IRequest<bool>, IRequiresValidation;

public sealed class SetVendorStatusValidator : AbstractValidator<SetVendorStatusCommand>
{
    private static readonly string[] Allowed = ["active", "inactive"];

    public SetVendorStatusValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Status)
            .Must(s => Allowed.Contains(s?.Trim().ToLowerInvariant()))
            .WithMessage($"Geçersiz durum. Beklenen: {string.Join(", ", Allowed)}.");
    }
}

internal sealed class SetVendorStatusHandler(IApplicationDbContext db)
    : IRequestHandler<SetVendorStatusCommand, bool>
{
    public async ValueTask<bool> Handle(SetVendorStatusCommand request, CancellationToken cancellationToken)
    {
        var vendor = await db.Vendors.FirstOrDefaultAsync(v => v.Id == request.Id, cancellationToken);
        if (vendor is null) return false;

        vendor.SetStatus(request.Status);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
