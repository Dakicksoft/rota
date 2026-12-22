using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Contracts;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Müşteri ve taşıyıcı sözleşmeleri. Tarife "kaç lira", sözleşme "kime, ne zamana
/// kadar, hangi şartla" sorusunu yanıtlar.
/// </summary>
public sealed class ContractEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/contracts").WithTags("contracts").RequireAuthorization();

        group.MapGet("/", async (ISender sender, ContractKind? kind = null, ContractStatus? status = null) =>
                TypedResults.Ok(await sender.Send(new GetContractsQuery(kind, status))))
            .RequireAuthorization(Permissions.FreightListTariff)
            .Produces<IReadOnlyList<ContractDto>>()
            .WithSummary("Sözleşmeler ve şartları");

        group.MapGet("/overview", async (ISender sender, int withinDays = 60) =>
                TypedResults.Ok(await sender.Send(new GetContractOverviewQuery(withinDays))))
            .RequireAuthorization(Permissions.FreightListTariff)
            .Produces<ContractOverviewDto>()
            .WithSummary("Süresi yaklaşan sözleşmeler ve fesih bildirim tarihleri");

        group.MapPost("/", async (ContractBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new CreateContractCommand(
                    body.Title, body.Kind, body.PartyId, body.StartsOn, body.EndsOn,
                    body.AutoRenews, body.RenewalMonths, body.FreightTariffId,
                    body.Terms, body.Notes)) }))
            .RequireAuthorization(Permissions.FreightManageTariff)
            .WithSummary("Sözleşme oluştur (taslak)");

        foreach (var action in new[] { "activate", "renew", "terminate" })
        {
            var name = action;

            group.MapPost($"/{{id:guid}}/{name}", async (Guid id, ReasonBody? body, ISender sender) =>
                {
                    var result = await sender.Send(new ContractActionCommand(id, name, body?.Reason));
                    return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
                })
                .RequireAuthorization(Permissions.FreightManageTariff)
                .WithSummary(name switch
                {
                    "activate" => "Sözleşmeyi yürürlüğe al",
                    "renew" => "Sözleşmeyi uzat",
                    _ => "Sözleşmeyi feshet",
                });
        }

        group.MapPost("/{id:guid}/terms", async (Guid id, TermBody body, ISender sender) =>
            {
                var result = await sender.Send(new SetContractTermCommand(id, body.Type, body.Value));
                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FreightManageTariff)
            .WithSummary("Sözleşme şartı ekle ya da güncelle");
    }

    public sealed record ContractBody(
        string Title, ContractKind Kind, Guid PartyId, DateOnly StartsOn, DateOnly? EndsOn = null,
        bool AutoRenews = false, int RenewalMonths = 12, Guid? FreightTariffId = null,
        Dictionary<ContractTermType, long>? Terms = null, string? Notes = null);

    public sealed record ReasonBody(string? Reason = null);
    public sealed record TermBody(ContractTermType Type, long Value);
}
