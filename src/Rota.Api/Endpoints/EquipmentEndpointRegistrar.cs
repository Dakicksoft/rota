using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Equipment;
using Rota.Domain.Packing;

namespace Rota.Api.Endpoints;

/// <summary>
/// Ekipman ve soğuk zincir uçları. Aracın donanımı araç yetkisiyle, yükün gereksinimi
/// sipariş yetkisiyle yönetilir — ikisi farklı roller tarafından girilir.
/// </summary>
public sealed class EquipmentEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        routes.MapPut("/int/v1/vehicles/{id:guid}/equipment", async (
                Guid id, VehicleEquipmentBody body, ISender sender) =>
            {
                try
                {
                    return await sender.Send(new SetVehicleEquipmentCommand(
                        id, body.Equipment, body.MinTemperatureC, body.MaxTemperatureC, body.HasMultiTemperature))
                        ? Results.NoContent() : Results.NotFound();
                }
                catch (ArgumentException ex)
                {
                    return Results.UnprocessableEntity(new { error = ex.Message });
                }
            })
            .WithTags("vehicles")
            .RequireAuthorization(Permissions.FleetOpsUpdateVehicle)
            .WithSummary("Aracın ekipmanını ve soğutma aralığını belirle");

        routes.MapPut("/int/v1/orders/{orderId:guid}/requirements", async (
                Guid orderId, PayloadRequirementsBody body, ISender sender) =>
            {
                try
                {
                    return await sender.Send(new SetPayloadRequirementsCommand(
                        orderId, body.RequiredEquipment, body.Regime, body.MinTemperatureC, body.MaxTemperatureC))
                        ? Results.NoContent() : Results.NotFound();
                }
                catch (ArgumentException ex)
                {
                    return Results.UnprocessableEntity(new { error = ex.Message });
                }
            })
            .WithTags("orders")
            .RequireAuthorization(Permissions.FleetOpsUpdateOrder)
            .WithSummary("Yükün ekipman ve sıcaklık gereksinimini belirle");

        routes.MapGet("/int/v1/orders/{orderId:guid}/suitable-vehicles", async (
                Guid orderId, ISender sender, bool compatibleOnly = false) =>
                TypedResults.Ok(await sender.Send(new FindSuitableVehiclesQuery(orderId, compatibleOnly))))
            .WithTags("orders")
            .RequireAuthorization(Permissions.FleetOpsListVehicle)
            .Produces<IReadOnlyList<EquipmentMatch>>()
            .WithSummary("Yüke uygun araçlar ve uyumsuzluk sebepleri");
    }

    public sealed record VehicleEquipmentBody(
        EquipmentType? Equipment, decimal? MinTemperatureC, decimal? MaxTemperatureC, bool HasMultiTemperature);

    public sealed record PayloadRequirementsBody(
        EquipmentType? RequiredEquipment, TemperatureRegime Regime,
        decimal? MinTemperatureC, decimal? MaxTemperatureC);
}
