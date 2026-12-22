using System.Security.Claims;
using CleanArchitecture.Blazor.Infrastructure.Extensions;
using Mediator;
using Rota.Api.Authentication;
using Rota.Api.Authorization;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Vehicles.GetVehicles;

namespace Rota.Api.Endpoints;

/// <summary>
/// Public <c>/v1</c> API — makine-istemciler için, <see cref="ApiKeyDefaults.Scheme"/> (API anahtarı)
/// ile kimlik doğrular. Anahtarın şirketi (CompanyId claim'i) çok-kiracılık kapsamını, rolünün
/// Permission claim'leri de yetkiyi sağlar — konsol (cookie) ile aynı yetki modeli. Faz 2'de
/// Fleet-Ops kaynaklarıyla genişleyecek.
/// </summary>
public sealed class PublicApiEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/v1").WithTags("public-v1");

        group.MapGet("/me", (ClaimsPrincipal user) =>
            {
                var permissions = user.FindAll(Permissions.ClaimType)
                    .Select(c => c.Value)
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .ToArray();

                return TypedResults.Ok(new
                {
                    name = user.Identity?.Name,
                    companyId = user.GetCompanyId(),
                    environment = user.FindFirstValue("api_key_env"),
                    permissions,
                });
            })
            .RequireAuthorization(p => p
                .AddAuthenticationSchemes(ApiKeyDefaults.Scheme)
                .RequireAuthenticatedUser())
            .WithSummary("Anahtar kimliği (whoami)")
            .WithDescription("API anahtarının şirketini, ortamını ve etkin izinlerini döner.");

        group.MapGet("/vehicles", async (ISender sender, int page = 1, int pageSize = 20) =>
                TypedResults.Ok(await sender.Send(new GetVehiclesQuery(page, pageSize))))
            .RequireAuthorization(p => p
                .AddAuthenticationSchemes(ApiKeyDefaults.Scheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.FleetOpsListVehicle)))
            .Produces<PaginatedResult<VehicleDto>>()
            .WithSummary("Araçları listele (public)")
            .WithDescription("Anahtarın şirketine ait araçları döner. fleet-ops:list:vehicle izni gerekir.");
    }
}
