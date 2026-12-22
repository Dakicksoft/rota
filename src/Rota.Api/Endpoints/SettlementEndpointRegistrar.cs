using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Settlements;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Taşıyıcı hakedişi uçları. Onay ve ödeme muhasebeye yazdığı için ayrı izinlere bağlı —
/// taslak hazırlamak ile gideri tahakkuk ettirmek farklı sorumluluklar.
/// </summary>
public sealed class SettlementEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/carrier-settlements")
            .WithTags("carrier-settlements").RequireAuthorization();

        group.MapGet("/", async (ISender sender,
                int page = 1, int pageSize = 20, SettlementStatus? status = null, Guid? vendorId = null) =>
                TypedResults.Ok(await sender.Send(new GetSettlementsQuery(page, pageSize, status, vendorId))))
            .RequireAuthorization(Permissions.SettlementsListSettlement)
            .Produces<PaginatedResult<SettlementDto>>()
            .WithSummary("Hakedişleri listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetSettlementQuery(id)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.SettlementsListSettlement)
            .Produces<SettlementDetailDto>()
            .WithSummary("Hakediş detayı (satırlarla)");

        group.MapPost("/draft", async (BuildDraftBody body, ISender sender) =>
            {
                var result = await sender.Send(new BuildSettlementDraftCommand(
                    body.VendorId, body.PeriodStart, body.PeriodEnd));

                return result.Succeeded
                    ? Results.Ok(new { id = result.SettlementId, total = result.Total })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.SettlementsManageSettlement)
            .WithSummary("Dönem için hakediş taslağı üret");

        group.MapPost("/{id:guid}/lines", async (Guid id, AddLineBody body, ISender sender) =>
                await sender.Send(new AddSettlementLineCommand(
                    id, body.Type, body.Description, body.Amount, body.Quantity, body.Notes)) is { } lineId
                    ? Results.Ok(new { id = lineId })
                    : Results.UnprocessableEntity(new { error = "Satır eklenemedi — hakediş onaylanmış olabilir." }))
            .RequireAuthorization(Permissions.SettlementsManageSettlement)
            .WithSummary("Hakedişe satır ekle (kesinti, avans mahsubu, ek tutar)");

        group.MapDelete("/lines/{lineId:guid}", async (Guid lineId, ISender sender) =>
                await sender.Send(new RemoveSettlementLineCommand(lineId))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.SettlementsManageSettlement)
            .WithSummary("Hakediş satırını sil");

        group.MapPost("/{id:guid}/approve", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new ApproveSettlementCommand(id));
                return result.Succeeded
                    ? Results.Ok(new { total = result.Total })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.SettlementsApproveSettlement)
            .WithSummary("Onayla — gideri tahakkuk ettirir (740 borç / 320 alacak)");

        group.MapPost("/{id:guid}/payments", async (Guid id, PaymentBody body, ISender sender) =>
            {
                var result = await sender.Send(new PaySettlementCommand(
                    id, body.Amount, body.FromBank, body.Reference));

                return result.Succeeded
                    ? Results.Ok(new { outstanding = result.Total })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.SettlementsApproveSettlement)
            .WithSummary("Ödeme işle (320 borç / 102 veya 100 alacak)");

        group.MapPost("/{id:guid}/cancel", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new CancelSettlementCommand(id));
                return result.Succeeded
                    ? Results.NoContent()
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.SettlementsManageSettlement)
            .WithSummary("İptal et — onaylıysa ters kayıtla nötrlenir");
    }

    public sealed record BuildDraftBody(Guid VendorId, DateOnly PeriodStart, DateOnly PeriodEnd);

    public sealed record AddLineBody(
        SettlementLineType Type, string Description, long Amount, decimal Quantity, string? Notes);

    public sealed record PaymentBody(long Amount, bool FromBank, string? Reference);
}
