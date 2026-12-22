using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.FuelReports;
using Rota.Application.Features.Issues;
using Rota.Application.Features.Maintenances;

namespace Rota.Api.Endpoints;

/// <summary>Yakıt/arıza/bakım uçları (konsol) — Fleet-Ops ek modülleri.</summary>
public sealed class FleetOpsAdjunctEndpointRegistrar : IEndpointRegistrar
{
    public sealed record StatusRequest(string Status);

    /// <summary>Kimlik yoldan geldiği için gövdede yok.</summary>
    public sealed record MaintenanceUpdateBody(
        string Title, Guid? VehicleId = null, string? Type = null, string? Description = null,
        long? LaborCost = null, long? PartsCost = null, DateTime? ScheduledAt = null, double? Odometer = null);

    public sealed record IssueUpdateBody(
        string Title, string? Category = null, string? Type = null, string? Priority = null,
        string? Report = null, Guid? VehicleId = null, Guid? DriverId = null);

    public sealed record FuelReportUpdateBody(
        Guid? VehicleId = null, Guid? DriverId = null, double? Volume = null, string? VolumeUnit = null,
        long? Amount = null, double? Odometer = null, string? Notes = null);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        // ── Yakıt raporları ──────────────────────────────────────────────────
        var fuel = routes.MapGroup("/int/v1/fuel-reports").WithTags("fuel-reports").RequireAuthorization();

        fuel.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, Guid? vehicleId = null) =>
                TypedResults.Ok(await sender.Send(new GetFuelReportsQuery(page, pageSize, vehicleId))))
            .RequireAuthorization(Permissions.FleetOpsListFuelReport)
            .Produces<PaginatedResult<FuelReportDto>>()
            .WithSummary("Yakıt raporlarını listele");

        fuel.MapPost("/", async (CreateFuelReportCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.FleetOpsCreateFuelReport)
            .WithSummary("Yakıt raporu oluştur");

        fuel.MapPut("/{id:guid}", async (Guid id, FuelReportUpdateBody body, ISender sender) =>
                await sender.Send(new UpdateFuelReportCommand(
                        id, body.VehicleId, body.DriverId, body.Volume, body.VolumeUnit,
                        body.Amount, body.Odometer, body.Notes))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateFuelReport)
            .WithSummary("Yakıt raporunu düzelt")
            .WithDescription("Konum ve sefer bağı değişmez: ilkini sürücü uygulaması, ikincisini kârlılık akışı yazıyor.");

        fuel.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteFuelReportCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsDeleteFuelReport)
            .WithSummary("Yakıt raporu sil");

        // ── Arızalar ─────────────────────────────────────────────────────────
        var issues = routes.MapGroup("/int/v1/issues").WithTags("issues").RequireAuthorization();

        issues.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, string? status = null, Guid? vehicleId = null) =>
                TypedResults.Ok(await sender.Send(new GetIssuesQuery(page, pageSize, status, vehicleId))))
            .RequireAuthorization(Permissions.FleetOpsListIssue)
            .Produces<PaginatedResult<IssueDto>>()
            .WithSummary("Arızaları listele");

        issues.MapPost("/", async (CreateIssueCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.FleetOpsCreateIssue)
            .WithSummary("Arıza bildir");

        issues.MapPut("/{id:guid}", async (Guid id, IssueUpdateBody body, ISender sender) =>
                await sender.Send(new UpdateIssueCommand(
                        id, body.Title, body.Category, body.Type, body.Priority, body.Report,
                        body.VehicleId, body.DriverId))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsManageIssue)
            .WithSummary("Arıza bildirimini düzelt")
            .WithDescription("Durum ve çözüm zamanı değişmez — onların kendi ucu var.");

        issues.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteIssueCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsDeleteIssue)
            .WithSummary("Arıza kaydını sil")
            .WithDescription("Arızaya hiçbir kayıt referans vermiyor; engel yok.");

        issues.MapPost("/{id:guid}/status", async (Guid id, StatusRequest body, ISender sender) =>
                await sender.Send(new UpdateIssueStatusCommand(id, body.Status)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsManageIssue)
            .WithSummary("Arıza durumunu güncelle (resolved → çözüldü olarak işaretler)");

        // ── Bakımlar ─────────────────────────────────────────────────────────
        var maintenance = routes.MapGroup("/int/v1/maintenances").WithTags("maintenances").RequireAuthorization();

        maintenance.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, string? status = null, Guid? vehicleId = null) =>
                TypedResults.Ok(await sender.Send(new GetMaintenancesQuery(page, pageSize, status, vehicleId))))
            .RequireAuthorization(Permissions.FleetOpsListMaintenance)
            .Produces<PaginatedResult<MaintenanceDto>>()
            .WithSummary("Bakımları listele");

        maintenance.MapPost("/", async (CreateMaintenanceCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.FleetOpsCreateMaintenance)
            .WithSummary("Bakım kaydı oluştur");

        maintenance.MapPut("/{id:guid}", async (Guid id, MaintenanceUpdateBody body, ISender sender) =>
                await sender.Send(new UpdateMaintenanceCommand(
                        id, body.VehicleId, body.Title, body.Type, body.Description,
                        body.LaborCost, body.PartsCost, body.ScheduledAt, body.Odometer))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsManageMaintenance)
            .WithSummary("Bakım kaydını düzelt")
            .WithDescription("Toplam maliyet işçilik + parçadan yeniden hesaplanır; durum değişmez.");

        maintenance.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteMaintenanceCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsDeleteMaintenance)
            .WithSummary("Bakım kaydını sil");

        maintenance.MapPost("/{id:guid}/status", async (Guid id, StatusRequest body, ISender sender) =>
                await sender.Send(new UpdateMaintenanceStatusCommand(id, body.Status)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsManageMaintenance)
            .WithSummary("Bakım durumunu güncelle (completed → tamamlandı olarak işaretler)");
    }
}
