using Rota.Application.Common.Security;
using Microsoft.AspNetCore.Authorization;

namespace Rota.Api.Authorization;

/// <summary>
/// <see cref="PermissionRequirement"/>'ı, principal'daki <b>Permission</b> claim'lerine karşı joker
/// eşleştirmeyle sınar. İzinler login'de <see cref="Rota.Api.Identity.ApplicationUserClaimsPrincipalFactory"/>
/// tarafından ASP.NET Identity rol claim'lerinden basılır; dolayısıyla burada DB erişimi yoktur.
/// </summary>
public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.User.Identity is { IsAuthenticated: true })
        {
            var granted = context.User
                .FindAll(Permissions.ClaimType)
                .Select(c => c.Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (PermissionMatcher.IsGranted(granted, requirement.Permission))
                context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
