using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Compliance.Uetds;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// U-ETDS eşya bildirimi uçları. Bildirim resmî bir yükümlülük olduğu için kuyruğa alma,
/// yeniden deneme ve iptal sefer yönetim yetkisi ister.
/// </summary>
public sealed class UetdsEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/uetds").WithTags("uetds").RequireAuthorization();

        group.MapGet("/", async (ISender sender, UetdsBildirimDurumu? status = null, int take = 200) =>
                TypedResults.Ok(await sender.Send(new GetUetdsNotificationsQuery(status, take))))
            .RequireAuthorization(Permissions.FleetOpsListManifest)
            .Produces<UetdsBoardDto>()
            .WithSummary("Bildirim panosu ve durum sayıları");

        group.MapGet("/manifests/{manifestId:guid}", async (Guid manifestId, ISender sender) =>
                await sender.Send(new GetManifestUetdsQuery(manifestId)) is { } dto
                    ? Results.Ok(dto)
                    : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewManifest)
            .Produces<UetdsNotificationDto>()
            .WithSummary("Seferin bildirim durumu");

        group.MapGet("/manifests/{manifestId:guid}/preview", async (Guid manifestId, ISender sender) =>
                TypedResults.Ok(new { missing = await sender.Send(new PreviewUetdsQuery(manifestId)) }))
            .RequireAuthorization(Permissions.FleetOpsViewManifest)
            .WithSummary("Bildirim eksikleri — gönderim yapmaz");

        group.MapPost("/manifests/{manifestId:guid}/queue", async (Guid manifestId, ISender sender) =>
            {
                var result = await sender.Send(new QueueUetdsCommand(manifestId));

                return result.Success
                    ? Results.NoContent()
                    : Results.BadRequest(new { error = result.Error, missing = result.Missing ?? [] });
            })
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Bildirimi hazırla ve kuyruğa al");

        group.MapPost("/manifests/{manifestId:guid}/cancel", async (
                Guid manifestId, CancelBody? body, ISender sender) =>
            {
                var result = await sender.Send(new CancelUetdsCommand(manifestId, body?.Reason));
                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Bildirimi bakanlıkta iptal et");

        group.MapPost("/{id:guid}/requeue", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new RequeueUetdsCommand(id));
                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .WithSummary("Başarısız bildirimi yeniden dene");

        group.MapPost("/process", async (ISender sender, int limit = 50) =>
                TypedResults.Ok(await sender.Send(new ProcessUetdsQueueCommand(limit))))
            .RequireAuthorization(Permissions.FleetOpsManageManifest)
            .Produces<UetdsRunResult>()
            .WithSummary("Kuyruğu şimdi işlet");
    }

    public sealed record CancelBody(string? Reason);
}
