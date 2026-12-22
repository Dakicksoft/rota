using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.ApiKeys.GetApiKeys;

/// <summary>Sır/hash içermez — yalnızca tanıtıcı ön ek ve meta veriler.</summary>
public sealed record ApiKeyDto(
    Guid Id, string Name, string Prefix, string Environment, string Role,
    DateTime? LastUsedAt, DateTime? ExpiresAt, bool IsActive, DateTime? Created);

/// <summary>Aktif şirketin API anahtarları (şirket kapsamı global query filter ile).</summary>
public sealed record GetApiKeysQuery : IRequest<IReadOnlyList<ApiKeyDto>>;

internal sealed class GetApiKeysHandler(IApplicationDbContext db) : IRequestHandler<GetApiKeysQuery, IReadOnlyList<ApiKeyDto>>
{
    public async ValueTask<IReadOnlyList<ApiKeyDto>> Handle(GetApiKeysQuery request, CancellationToken cancellationToken)
    {
        return await db.ApiKeys
            .AsNoTracking()
            .OrderByDescending(k => k.Created)
            .Select(k => new ApiKeyDto(
                k.Id, k.Name, k.Prefix, k.Environment.ToString(), k.Role,
                k.LastUsedAt, k.ExpiresAt, k.IsActive, k.Created))
            .ToListAsync(cancellationToken);
    }
}
