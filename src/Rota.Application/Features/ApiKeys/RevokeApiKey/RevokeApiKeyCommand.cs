using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.ApiKeys.RevokeApiKey;

/// <summary>Bir API anahtarını iptal eder (kullanılamaz kılar). Şirket kapsamı query filter ile
/// güvence altında — başka şirketin anahtarı iptal edilemez.</summary>
public sealed record RevokeApiKeyCommand(Guid Id) : IRequest<bool>;

internal sealed class RevokeApiKeyHandler(IApplicationDbContext db) : IRequestHandler<RevokeApiKeyCommand, bool>
{
    public async ValueTask<bool> Handle(RevokeApiKeyCommand request, CancellationToken cancellationToken)
    {
        var apiKey = await db.ApiKeys.FirstOrDefaultAsync(k => k.Id == request.Id, cancellationToken);
        if (apiKey is null)
            return false;

        apiKey.Revoke();
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
