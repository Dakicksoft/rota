using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;

namespace Rota.Application.Features.Iam.GetRoles;

public sealed record RoleDto(
    Guid Id, string Name, string? DisplayName, string? Description, bool IsSystem, IReadOnlyList<string> Permissions);

/// <summary>
/// Sistem rolleri (ASP.NET Identity) ve her rolün izinleri (Permission rol claim'leri).
/// Roller globaldir; şirket-başı atama <c>CompanyUser.Role</c> ile yapılır.
/// </summary>
public sealed record GetRolesQuery : IRequest<IReadOnlyList<RoleDto>>;

internal sealed class GetRolesHandler(IApplicationDbContext db) : IRequestHandler<GetRolesQuery, IReadOnlyList<RoleDto>>
{
    public async ValueTask<IReadOnlyList<RoleDto>> Handle(GetRolesQuery request, CancellationToken cancellationToken)
    {
        var roles = await db.Roles
            .OrderBy(r => r.Name)
            .Select(r => new { r.Id, r.Name, r.DisplayName, r.Description, r.IsSystem })
            .ToListAsync(cancellationToken);

        if (roles.Count == 0)
            return [];

        var roleIds = roles.Select(r => r.Id).ToList();

        var permRows = await db.RoleClaims
            .Where(rc => rc.ClaimType == Permissions.ClaimType && roleIds.Contains(rc.RoleId))
            .Select(rc => new { rc.RoleId, rc.ClaimValue })
            .ToListAsync(cancellationToken);

        var permsByRole = permRows
            .Where(x => x.ClaimValue != null)
            .GroupBy(x => x.RoleId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<string>)g.Select(x => x.ClaimValue!).OrderBy(n => n, StringComparer.Ordinal).ToList());

        return roles
            .Select(r => new RoleDto(
                r.Id, r.Name ?? string.Empty, r.DisplayName, r.Description, r.IsSystem,
                permsByRole.TryGetValue(r.Id, out var names) ? names : []))
            .ToList();
    }
}
