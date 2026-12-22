using System.Security.Claims;
using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;

namespace Rota.Application.Features.Iam.GetMyPermissions;

/// <summary>
/// Giriş yapan kullanıcının aktif şirketteki etkin izinleri (konsol UI'daki yetki kapıları için).
/// İzinler login'de principal'a Permission claim'i olarak basıldığından, doğrudan oturumdan okunur.
/// </summary>
public sealed record GetMyPermissionsQuery : IRequest<IReadOnlyList<string>>;

internal sealed class GetMyPermissionsHandler(ICurrentUserAccessor currentUser)
    : IRequestHandler<GetMyPermissionsQuery, IReadOnlyList<string>>
{
    public ValueTask<IReadOnlyList<string>> Handle(GetMyPermissionsQuery request, CancellationToken cancellationToken)
    {
        if (currentUser.User is not { } user)
            return ValueTask.FromResult<IReadOnlyList<string>>([]);

        IReadOnlyList<string> permissions = user
            .FindAll(Permissions.ClaimType)
            .Select(c => c.Value)
            .Distinct()
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        return ValueTask.FromResult(permissions);
    }
}
