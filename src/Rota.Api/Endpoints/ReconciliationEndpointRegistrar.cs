using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Ledger.Reconciliation;
using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Api.Endpoints;

/// <summary>
/// Mutabakat ve Ba/Bs uçları.
///
/// <para>Yanıt ucu kimlik doğrulaması istemez: karşı taraf sisteme kullanıcı açmadan
/// mutabık kalabilmeli. Erişimi jeton sağlar — bağlantıyı bilmeyen başkasının bakiyesini
/// göremez.</para>
/// </summary>
public sealed class ReconciliationEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/reconciliation")
            .WithTags("reconciliation").RequireAuthorization();

        group.MapGet("/", async (
                ISender sender, ReconciliationStatus? status = null, int? year = null, int? month = null) =>
                TypedResults.Ok(await sender.Send(new GetReconciliationsQuery(status, year, month))))
            .RequireAuthorization(Permissions.LedgerListAccount)
            .Produces<IReadOnlyList<ReconciliationDto>>()
            .WithSummary("Mutabakat talepleri");

        group.MapPost("/generate", async (GenerateBody body, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GenerateReconciliationsCommand(
                    body.Kind, body.Year, body.Month))))
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .Produces<IReadOnlyList<ReconciliationDto>>()
            .WithSummary("Dönem için mutabakat talepleri üret");

        group.MapPost("/{id:guid}/send", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new SendReconciliationCommand(id));
                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .WithSummary("Talebi karşı tarafa gönder");

        var baBs = routes.MapGroup("/int/v1/ledger/babs").WithTags("babs").RequireAuthorization();

        baBs.MapGet("/", async (
                ISender sender, int? year = null, int? month = null,
                long? threshold = null, bool excludeElectronic = true) =>
                TypedResults.Ok(await sender.Send(new GetBaBsReportQuery(
                    year, month, threshold, excludeElectronic))))
            .RequireAuthorization(Permissions.LedgerListAccount)
            .Produces<BaBsReportDto>()
            .WithSummary("Form malım ve hizmet alım/satış dönem bildirimi");

        // ── Karşı tarafın jetonla eriştiği uçlar ────────────────────────────────
        var publicGroup = routes.MapGroup("/mutabakat").WithTags("reconciliation").AllowAnonymous();

        publicGroup.MapGet("/{token}", async (string token, ISender sender) =>
            {
                var view = await sender.Send(new ViewReconciliationQuery(token));
                return view is null ? Results.NotFound() : Results.Ok(view);
            })
            .Produces<ReconciliationView>()
            .WithSummary("Mutabakat özetini jetonla görüntüle");

        publicGroup.MapPost("/{token}", async (string token, RespondBody body, ISender sender) =>
            {
                var result = await sender.Send(new RespondReconciliationCommand(
                    token, body.TheirAmount, body.Note));

                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .WithSummary("Mutabakatı jetonla yanıtla");
    }

    public sealed record GenerateBody(ReconciliationKind Kind, int Year, int Month);
    public sealed record RespondBody(long TheirAmount, string? Note = null);
}
