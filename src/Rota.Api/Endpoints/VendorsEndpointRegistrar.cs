using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Vendors;
using Rota.Application.Features.Vendors.CreateVendor;
using Rota.Application.Features.Vendors.DeleteVendor;
using Rota.Application.Features.Vendors.GetVendor;
using Rota.Application.Features.Vendors.GetVendors;
using Rota.Application.Features.Vendors.SetVendorStatus;
using Rota.Application.Features.Vendors.UpdateVendor;

namespace Rota.Api.Endpoints;

/// <summary>Tedarikçi/taşıyıcı uçları (konsol).</summary>
public sealed class VendorsEndpointRegistrar : IEndpointRegistrar
{
    /// <summary>Kimlik yoldan geldiği için gövdede yok.</summary>
    public sealed record UpdateVendorRequest(
        string Name, string? Type = null, string? Email = null, string? Phone = null,
        string? Website = null, string? BusinessId = null, Guid? PlaceId = null, string? Notes = null);

    public sealed record VendorStatusRequest(string Status);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/vendors").WithTags("vendors").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, string? search = null) =>
                TypedResults.Ok(await sender.Send(new GetVendorsQuery(page, pageSize, search))))
            .RequireAuthorization(Permissions.FleetOpsListVendor)
            .Produces<PaginatedResult<VendorDto>>()
            .WithSummary("Tedarikçileri listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetVendorQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewVendor)
            .Produces<VendorDto>()
            .WithSummary("Tedarikçi detayı");

        group.MapPost("/", async (CreateVendorCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.FleetOpsCreateVendor)
            .WithSummary("Tedarikçi oluştur");

        group.MapPut("/{id:guid}", async (Guid id, UpdateVendorRequest body, ISender sender) =>
                await sender.Send(new UpdateVendorCommand(
                        id, body.Name, body.Type, body.Email, body.Phone,
                        body.Website, body.BusinessId, body.PlaceId, body.Notes))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateVendor)
            .WithSummary("Tedarikçi künyesini güncelle")
            .WithDescription("Vergi kimliğinin kendi ucu var — VKN/TCKN doğrulaması orada yapılıyor.");

        group.MapPost("/{id:guid}/status", async (Guid id, VendorStatusRequest body, ISender sender) =>
                await sender.Send(new SetVendorStatusCommand(id, body.Status))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateVendor)
            .WithSummary("Tedarikçiyi pasife al / yeniden aç")
            .WithDescription("status=active | inactive");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new DeleteVendorCommand(id));

                if (!result.Found) return Results.NotFound();

                // 409: kayıt duruyor, engelleyen şey tedarikçinin ticari geçmişi.
                return result.Deleted
                    ? Results.NoContent()
                    : Results.Conflict(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsDeleteVendor)
            .WithSummary("Tedarikçi sil")
            .WithDescription("Satın alma, hakediş, çek/senet ya da siparişi olan tedarikçi silinmez — 409 döner.");
    }
}
