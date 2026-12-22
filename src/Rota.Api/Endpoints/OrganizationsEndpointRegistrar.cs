using Mediator;
using Rota.Application.Features.Organizations.GetMyCompanies;

namespace Rota.Api.Endpoints;

/// <summary>Organizasyon (şirket/tenant) uçları — org switcher ve üyelik.</summary>
public sealed class OrganizationsEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/companies").WithTags("companies").RequireAuthorization();

        group.MapGet("/mine", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetMyCompaniesQuery())))
            .Produces<IReadOnlyList<CompanySummaryDto>>()
            .WithSummary("Üyesi olduğum şirketler")
            .WithDescription("Giriş yapan kullanıcının üye olduğu şirketleri (org switcher için) döner.");
    }
}
