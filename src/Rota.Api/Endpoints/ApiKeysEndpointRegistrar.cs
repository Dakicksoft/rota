using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.ApiKeys.CreateApiKey;
using Rota.Application.Features.ApiKeys.GetApiKeys;
using Rota.Application.Features.ApiKeys.RevokeApiKey;

namespace Rota.Api.Endpoints;

/// <summary>
/// API anahtarı yönetimi (konsol, cookie kimliği + IAM izni). Anahtarlar makine-istemcilerin
/// public <c>/v1</c> uçlarına erişimi içindir.
/// </summary>
public sealed class ApiKeysEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/api-keys").WithTags("api-keys").RequireAuthorization();

        group.MapGet("/", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetApiKeysQuery())))
            .RequireAuthorization(Permissions.DevelopersListApiKey)
            .Produces<IReadOnlyList<ApiKeyDto>>()
            .WithSummary("API anahtarlarını listele")
            .WithDescription("Aktif şirketin API anahtarlarını (sır olmadan) döner.");

        group.MapPost("/", async (CreateApiKeyCommand command, ISender sender) =>
                TypedResults.Ok(await sender.Send(command)))
            .RequireAuthorization(Permissions.DevelopersManageApiKey)
            .Produces<CreateApiKeyResult>()
            .WithSummary("API anahtarı oluştur")
            .WithDescription("Yeni bir anahtar üretir. Tam anahtar yalnızca bu yanıtta bir kez döner; sunucuda saklanmaz.");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new RevokeApiKeyCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.DevelopersManageApiKey)
            .WithSummary("API anahtarını iptal et")
            .WithDescription("Anahtarı kullanılamaz kılar (geri alınamaz).");
    }
}
