using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Audit;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Denetim izi uçları. İz, başka kullanıcıların yaptığı değişiklikleri gösterdiği için
/// ayrı ve dar bir izne bağlı.
/// </summary>
public sealed class AuditEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/audit").WithTags("audit").RequireAuthorization();

        group.MapGet("/", async (
                ISender sender, string? tableName = null, AuditType? auditType = null,
                Guid? userId = null, DateTime? from = null, DateTime? to = null,
                int page = 1, int pageSize = 25) =>
                TypedResults.Ok(await sender.Send(new GetAuditTrailsQuery(
                    tableName, auditType, userId, from, to, page, pageSize))))
            .RequireAuthorization(Permissions.AuditViewTrail)
            .Produces<PaginatedResult<AuditTrailDto>>()
            .WithSummary("Değişiklik kayıtları (yeniden eskiye)");

        group.MapGet("/tables", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetAuditTablesQuery())))
            .RequireAuthorization(Permissions.AuditViewTrail)
            .Produces<IReadOnlyList<string>>()
            .WithSummary("İz bulunan kayıt tipleri");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetAuditTrailQuery(id)) is { } detail
                    ? Results.Ok(detail) : Results.NotFound())
            .RequireAuthorization(Permissions.AuditViewTrail)
            .Produces<AuditTrailDetailDto>()
            .WithSummary("Değişikliğin alan bazında öncesi/sonrası");
    }
}
