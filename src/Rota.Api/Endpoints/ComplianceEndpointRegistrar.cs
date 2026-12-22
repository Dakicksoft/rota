using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Compliance;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Araç ve sürücü belgeleri, yola çıkabilirlik kontrolü.
/// </summary>
public sealed class ComplianceEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/compliance").WithTags("compliance").RequireAuthorization();

        group.MapGet("/documents", async (
                ISender sender, DocumentHolderType holderType, Guid holderId,
                bool includeArchived = false) =>
                TypedResults.Ok(await sender.Send(new GetDocumentsQuery(
                    holderType, holderId, includeArchived))))
            .RequireAuthorization(Permissions.FleetOpsViewVehicle)
            .Produces<IReadOnlyList<ComplianceDocumentDto>>()
            .WithSummary("Bir aracın ya da sürücünün belgeleri");

        group.MapPost("/documents", async (DocumentBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new UpsertDocumentCommand(
                    body.HolderType, body.HolderId, body.Type, body.IssuedOn, body.ExpiresOn,
                    body.DocumentNumber, body.IssuingAuthority, body.FileId, body.Notes)) }))
            .RequireAuthorization(Permissions.FleetOpsUpdateVehicle)
            .WithSummary("Belge ekle ya da yenile (eskisi arşive düşer)");

        group.MapPost("/documents/{id:guid}/archive", async (Guid id, ISender sender) =>
                await sender.Send(new ArchiveDocumentCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateVehicle)
            .WithSummary("Belgeyi arşivle");

        group.MapGet("/dispatch-check", async (
                ISender sender, Guid? vehicleId = null, Guid? driverId = null, DateOnly? onDate = null) =>
                TypedResults.Ok(await sender.Send(new CheckDispatchQuery(vehicleId, driverId, onDate))))
            .RequireAuthorization(Permissions.FleetOpsViewVehicle)
            .Produces<DispatchCheckDto>()
            .WithSummary("Araç + sürücü yola çıkabilir mi");

        group.MapGet("/fleet", async (ISender sender, int withinDays = 30) =>
                TypedResults.Ok(await sender.Send(new GetFleetComplianceQuery(withinDays))))
            .RequireAuthorization(Permissions.FleetOpsViewVehicle)
            .Produces<FleetComplianceDto>()
            .WithSummary("Filo uygunluk panosu ve süresi yaklaşan belgeler");
    }

    public sealed record DocumentBody(
        DocumentHolderType HolderType, Guid HolderId, ComplianceDocumentType Type,
        DateOnly IssuedOn, DateOnly? ExpiresOn = null, string? DocumentNumber = null,
        string? IssuingAuthority = null, Guid? FileId = null, string? Notes = null);
}
