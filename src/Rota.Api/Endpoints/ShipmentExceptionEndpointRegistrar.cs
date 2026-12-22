using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.ShipmentExceptions;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Sevkiyat istisnası uçları. Sorumluluk atama ve tazminat kapatma ayrı izne bağlı:
/// ikisi de para doğurur, sahadan bildirim yapmakla aynı sorumluluk değildir.
/// </summary>
public sealed class ShipmentExceptionEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/shipment-exceptions")
            .WithTags("shipment-exceptions").RequireAuthorization();

        group.MapGet("/", async (
                ISender sender, ShipmentExceptionStatus? status = null,
                ShipmentExceptionType? type = null, DelayFaultParty? faultParty = null,
                Guid? orderId = null, bool openOnly = false, int page = 1, int pageSize = 25) =>
                TypedResults.Ok(await sender.Send(new GetShipmentExceptionsQuery(
                    status, type, faultParty, orderId, openOnly, page, pageSize))))
            .RequireAuthorization(Permissions.ExceptionsListException)
            .Produces<PaginatedResult<ShipmentExceptionDto>>()
            .WithSummary("Sevkiyat istisnaları");

        group.MapGet("/summary", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetShipmentExceptionSummaryQuery())))
            .RequireAuthorization(Permissions.ExceptionsListException)
            .Produces<ShipmentExceptionSummaryDto>()
            .WithSummary("Açık istisna ve tazminat özeti");

        group.MapPost("/", async (ReportBody body, ISender sender) =>
                await sender.Send(new ReportShipmentExceptionCommand(
                    body.OrderId, body.Type, body.Description, body.OccurredAt, body.WaypointId,
                    body.ParcelId, body.AffectedQuantity, body.ClaimAmount,
                    body.EvidenceFileId, body.EdiReasonCode)) is { } id
                    ? Results.Ok(new { id }) : Results.NotFound())
            .RequireAuthorization(Permissions.ExceptionsReportException)
            .WithSummary("İstisna bildir (sipariş bulunamazsa 404)");

        group.MapPut("/{id:guid}/fault", async (Guid id, FaultBody body, ISender sender) =>
                await sender.Send(new AssignExceptionFaultCommand(id, body.FaultParty))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.ExceptionsManageException)
            .WithSummary("Sorumluluğu belirle");

        group.MapPut("/{id:guid}/claim", async (Guid id, ClaimBody body, ISender sender) =>
                await sender.Send(new UpdateExceptionClaimCommand(
                    id, body.ClaimAmount, body.EvidenceFileId, body.EdiReasonCode))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.ExceptionsManageException)
            .WithSummary("Tazminat talebini ve kanıtı güncelle");

        group.MapPost("/{id:guid}/resolve", async (Guid id, ResolveBody body, ISender sender) =>
                await sender.Send(new ResolveShipmentExceptionCommand(id, body.SettledAmount, body.Note))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.ExceptionsManageException)
            .WithSummary("İstisnayı kapat (ödenen tutarla birlikte)");

        group.MapPost("/{id:guid}/reject", async (Guid id, RejectBody body, ISender sender) =>
                await sender.Send(new RejectShipmentExceptionCommand(id, body.Reason))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.ExceptionsManageException)
            .WithSummary("Tazminat talebini reddet");
    }

    public sealed record ReportBody(
        Guid OrderId, ShipmentExceptionType Type, string Description, DateTime? OccurredAt,
        Guid? WaypointId, Guid? ParcelId, int? AffectedQuantity, long? ClaimAmount,
        Guid? EvidenceFileId, string? EdiReasonCode);

    public sealed record FaultBody(DelayFaultParty FaultParty);
    public sealed record ClaimBody(long? ClaimAmount, Guid? EvidenceFileId, string? EdiReasonCode);
    public sealed record ResolveBody(long SettledAmount, string? Note);
    public sealed record RejectBody(string Reason);
}
