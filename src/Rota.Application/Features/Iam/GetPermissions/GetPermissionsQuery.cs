using Mediator;
using Rota.Application.Common.Security;

namespace Rota.Application.Features.Iam.GetPermissions;

public sealed record PermissionDto(string Name, string Service, string Action, string Resource, string? Description);

/// <summary>
/// İzin kataloğu — kod tarafında sabit tanımlı (<see cref="Permissions.Catalog"/>). Ayrı bir
/// katalog tablosu yoktur; izinler ASP.NET Identity rol claim'lerinde tutulur. Rol tasarımı UI'ı için.
/// </summary>
public sealed record GetPermissionsQuery : IRequest<IReadOnlyList<PermissionDto>>;

internal sealed class GetPermissionsHandler : IRequestHandler<GetPermissionsQuery, IReadOnlyList<PermissionDto>>
{
    public ValueTask<IReadOnlyList<PermissionDto>> Handle(GetPermissionsQuery request, CancellationToken cancellationToken)
    {
        IReadOnlyList<PermissionDto> catalog = Permissions.Catalog
            .Select(d => new PermissionDto(d.Name, d.Service, d.Action, d.Resource, d.Description))
            .ToList();

        return ValueTask.FromResult(catalog);
    }
}
