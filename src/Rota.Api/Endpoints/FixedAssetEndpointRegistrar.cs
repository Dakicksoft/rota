using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.Ledger.Assets;
using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Api.Endpoints;

/// <summary>
/// Sabit kıymet ve amortisman uçları. Amortisman koşusu muhasebe kaydı doğurduğu için
/// yazma yetkisiyle korunur; önizleme okuma yetkisiyle çalışır.
/// </summary>
public sealed class FixedAssetEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ledger/assets").WithTags("assets").RequireAuthorization();

        group.MapGet("/", async (ISender sender, FixedAssetStatus? status = null) =>
                TypedResults.Ok(await sender.Send(new GetFixedAssetsQuery(status))))
            .RequireAuthorization(Permissions.LedgerListAccount)
            .Produces<AssetRegisterDto>()
            .WithSummary("Sabit kıymet defteri ve toplamları");

        group.MapGet("/{id:guid}/schedule", async (Guid id, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetDepreciationScheduleQuery(id))))
            .RequireAuthorization(Permissions.LedgerListAccount)
            .Produces<IReadOnlyList<DepreciationYearDto>>()
            .WithSummary("Kıymetin ömür boyu amortisman tablosu");

        group.MapPost("/", async (AssetBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new CreateFixedAssetCommand(
                    body.Name, body.Class, body.AcquiredOn, body.Cost, body.UsefulLifeYears,
                    body.Method, body.SalvageValue, body.VehicleId, body.SerialNumber,
                    body.Location, body.Notes, body.PostAcquisition)) }))
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .WithSummary("Kıymeti aktifleştir");

        group.MapGet("/depreciation", async (ISender sender, int? year = null, int? month = null) =>
                TypedResults.Ok(await sender.Send(new RunDepreciationCommand(year, month))))
            .RequireAuthorization(Permissions.LedgerListAccount)
            .Produces<DepreciationRunResult>()
            .WithSummary("Amortisman önizlemesi — kayıt yazmaz");

        group.MapPost("/depreciation", async (ISender sender, int? year = null, int? month = null) =>
                TypedResults.Ok(await sender.Send(new RunDepreciationCommand(year, month, Post: true))))
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .Produces<DepreciationRunResult>()
            .WithSummary("Dönemin amortismanını tahakkuk ettir");

        group.MapPost("/{id:guid}/dispose", async (Guid id, DisposeBody body, ISender sender) =>
            {
                var result = await sender.Send(new DisposeAssetCommand(
                    id, body.DisposedOn, body.Proceeds, body.CashAccountCode));

                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .WithSummary("Kıymeti sat ya da hurdaya ayır");
    }

    public sealed record AssetBody(
        string Name, AssetClass Class, DateOnly AcquiredOn, long Cost, int UsefulLifeYears,
        DepreciationMethod Method = DepreciationMethod.StraightLine, long SalvageValue = 0,
        Guid? VehicleId = null, string? SerialNumber = null, string? Location = null,
        string? Notes = null, bool PostAcquisition = true);

    public sealed record DisposeBody(DateOnly DisposedOn, long Proceeds, string? CashAccountCode = null);
}
