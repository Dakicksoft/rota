using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;

namespace Rota.Application.Features.Fleets.UpdateFleet;

/// <summary>
/// Filo künyesini günceller.
///
/// <para>Durum ayrı uçta: filoyu pasife almak künye düzenlemesinden farklı bir karar ve
/// aynı forma konsaydı kaydeden kullanıcı farkında olmadan filoyu kapatabilirdi.</para>
/// </summary>
public sealed record UpdateFleetCommand(
    Guid Id, string Name, string? Task, string? Color,
    Guid? ServiceAreaId, Guid? ZoneId, Guid? VendorId, Guid? ParentFleetId)
    : IRequest<UpdateFleetResult>, IRequiresValidation;

/// <summary>Bulunamadı ya da geçersiz bir üst filo verildi.</summary>
public sealed record UpdateFleetResult(bool Found, bool Updated, string? Error = null)
{
    public static readonly UpdateFleetResult NotFound = new(false, false);
    public static UpdateFleetResult Invalid(string error) => new(true, false, error);
    public static readonly UpdateFleetResult Ok = new(true, true);
}

public sealed class UpdateFleetValidator : AbstractValidator<UpdateFleetCommand>
{
    public UpdateFleetValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().WithMessage("Filo adı zorunludur.").MaximumLength(256);
    }
}

internal sealed class UpdateFleetHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateFleetCommand, UpdateFleetResult>
{
    public async ValueTask<UpdateFleetResult> Handle(UpdateFleetCommand request, CancellationToken cancellationToken)
    {
        var fleet = await db.Fleets.FirstOrDefaultAsync(f => f.Id == request.Id, cancellationToken);
        if (fleet is null)
            return UpdateFleetResult.NotFound;

        if (request.ParentFleetId is { } parentId)
        {
            // Kendi kendinin üstü olan filo, ağacı gezen her sorguyu sonsuz döngüye sokar.
            if (parentId == request.Id)
                return UpdateFleetResult.Invalid("Bir filo kendisinin üst filosu olamaz.");

            if (await IsDescendantAsync(parentId, request.Id, cancellationToken))
                return UpdateFleetResult.Invalid("Bir filo kendi alt filosunun altına taşınamaz.");
        }

        fleet.Update(
            request.Name, request.Task, request.Color,
            request.ServiceAreaId, request.ZoneId, request.VendorId, request.ParentFleetId);

        await db.SaveChangesAsync(cancellationToken);
        return UpdateFleetResult.Ok;
    }

    /// <summary>
    /// <paramref name="candidateParentId"/>, <paramref name="fleetId"/>'nin altında mı?
    /// Zincir yukarı doğru yürünüyor; adım sayısı sınırlı çünkü bozuk bir veride
    /// (elle kurulmuş döngü) bu döngü hiç bitmezdi.
    /// </summary>
    private async Task<bool> IsDescendantAsync(Guid candidateParentId, Guid fleetId, CancellationToken ct)
    {
        var current = candidateParentId;

        for (var step = 0; step < 32; step++)
        {
            var parent = await db.Fleets.AsNoTracking()
                .Where(f => f.Id == current)
                .Select(f => f.ParentFleetId)
                .FirstOrDefaultAsync(ct);

            if (parent is null) return false;
            if (parent == fleetId) return true;

            current = parent.Value;
        }

        return true; // Sınıra dayandıysak ağaç zaten bozuk; taşımayı reddet.
    }
}
