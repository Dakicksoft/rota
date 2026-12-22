using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Profitability;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Sefer gideri, standart maliyet ve kârlılık uçları. Kârlılık verisi ticari sırdır —
/// listeleme izni gider girmekten ayrı.
/// </summary>
public sealed class ProfitabilityEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        // ── Sefer giderleri ─────────────────────────────────────────────────────
        var expenses = routes.MapGroup("/int/v1/manifests/{manifestId:guid}/expenses")
            .WithTags("trip-expenses").RequireAuthorization();

        expenses.MapGet("/", async (Guid manifestId, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetTripExpensesQuery(manifestId))))
            .RequireAuthorization(Permissions.ProfitListExpense)
            .Produces<IReadOnlyList<TripExpenseDto>>()
            .WithSummary("Seferin gider kalemleri");

        expenses.MapPost("/", async (Guid manifestId, ExpenseBody body, ISender sender) =>
                await sender.Send(new AddTripExpenseCommand(
                    manifestId, body.Type, body.Amount, body.IncurredAt, body.Description,
                    body.DriverId, body.IsReimbursable, body.Notes)) is { } id
                    ? Results.Ok(new { id }) : Results.NotFound())
            .RequireAuthorization(Permissions.ProfitManageExpense)
            .WithSummary("Sefere gider ekle (harcırah, geçiş, konaklama…)");

        routes.MapDelete("/int/v1/trip-expenses/{id:guid}", async (Guid id, ISender sender) =>
            {
                try
                {
                    return await sender.Send(new DeleteTripExpenseCommand(id))
                        ? Results.NoContent() : Results.NotFound();
                }
                catch (InvalidOperationException ex)
                {
                    return Results.UnprocessableEntity(new { error = ex.Message });
                }
            })
            .WithTags("trip-expenses")
            .RequireAuthorization(Permissions.ProfitManageExpense)
            .WithSummary("Gider kalemini sil");

        // ── Standart maliyet ────────────────────────────────────────────────────
        var standards = routes.MapGroup("/int/v1/standard-costs")
            .WithTags("standard-costs").RequireAuthorization();

        standards.MapGet("/", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetStandardCostsQuery())))
            .RequireAuthorization(Permissions.ProfitListExpense)
            .Produces<IReadOnlyList<StandardCostDto>>()
            .WithSummary("Güzergâh standart maliyetleri");

        standards.MapPost("/", async (CreateStandardCostCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.ProfitManageStandard)
            .WithSummary("Standart maliyet tanımla");

        standards.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteStandardCostCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.ProfitManageStandard)
            .WithSummary("Standart maliyeti sil");

        // ── Kârlılık ────────────────────────────────────────────────────────────
        var profit = routes.MapGroup("/int/v1/profitability")
            .WithTags("profitability").RequireAuthorization();

        profit.MapGet("/trips/{manifestId:guid}", async (Guid manifestId, ISender sender) =>
                await sender.Send(new GetTripProfitabilityQuery(manifestId)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.ProfitViewReport)
            .Produces<TripProfitability>()
            .WithSummary("Sefer kâr/zarar dökümü (standart karşılaştırmasıyla)");

        profit.MapGet("/summary", async (ISender sender, DateTime from, DateTime to) =>
                TypedResults.Ok(await sender.Send(new GetProfitabilitySummaryQuery(from, to))))
            .RequireAuthorization(Permissions.ProfitViewReport)
            .Produces<ProfitabilitySummary>()
            .WithSummary("Dönem özeti ve güzergâh kârlılık sıralaması");
    }

    public sealed record ExpenseBody(
        TripExpenseType Type, long Amount, DateTime? IncurredAt, string? Description,
        Guid? DriverId, bool IsReimbursable, string? Notes);
}
