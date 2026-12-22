using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.People;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Personel kartı ve izin yönetimi. Ücret bilgisi taşıdığı için kadro yönetimi
/// yetkisiyle korunur.
/// </summary>
public sealed class HrEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/hr").WithTags("hr").RequireAuthorization();

        group.MapGet("/employees", async (
                ISender sender, bool activeOnly = true, Department? department = null) =>
                TypedResults.Ok(await sender.Send(new GetEmployeesQuery(activeOnly, department))))
            .RequireAuthorization(Permissions.HrListEmployee)
            .Produces<IReadOnlyList<EmployeeDto>>()
            .WithSummary("Personel listesi");

        group.MapGet("/overview", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetHrOverviewQuery())))
            .RequireAuthorization(Permissions.HrListEmployee)
            .Produces<HrOverviewDto>()
            .WithSummary("İzin bakiyeleri ve kadro özeti");

        group.MapPost("/employees", async (EmployeeBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new CreateEmployeeCommand(
                    body.FullName, body.HiredOn, body.GrossSalary, body.Department, body.Position,
                    body.EmploymentType, body.NationalId, body.SocialSecurityNo, body.BirthDate,
                    body.DriverId, body.Phone, body.Email, body.CarriedOverLeaveDays)) }))
            .RequireAuthorization(Permissions.HrManageEmployee)
            .WithSummary("Personel kartı aç");

        group.MapPost("/employees/{id:guid}/terminate", async (
                Guid id, TerminationBody body, ISender sender) =>
                Respond(await sender.Send(new TerminateEmployeeCommand(id, body.On, body.Reason))))
            .RequireAuthorization(Permissions.HrManageEmployee)
            .WithSummary("İşten ayrılış işle");

        group.MapGet("/leaves", async (ISender sender, LeaveStatus? status = null, Guid? employeeId = null) =>
                TypedResults.Ok(await sender.Send(new GetLeaveRequestsQuery(status, employeeId))))
            .RequireAuthorization(Permissions.HrListEmployee)
            .Produces<IReadOnlyList<LeaveRequestDto>>()
            .WithSummary("İzin talepleri");

        group.MapPost("/leaves", async (LeaveBody body, ISender sender) =>
                Respond(await sender.Send(new RequestLeaveCommand(
                    body.EmployeeId, body.Type, body.StartsOn, body.EndsOn, body.Days, body.Reason))))
            .RequireAuthorization(Permissions.HrManageEmployee)
            .WithSummary("İzin talebi oluştur");

        foreach (var action in new[] { "approve", "reject", "cancel" })
        {
            var name = action;

            group.MapPost($"/leaves/{{id:guid}}/{name}", async (Guid id, NoteBody? body, ISender sender) =>
                    Respond(await sender.Send(new LeaveActionCommand(id, name, body?.Note))))
                .RequireAuthorization(Permissions.HrApproveLeave)
                .WithSummary(name switch
                {
                    "approve" => "İzni onayla",
                    "reject" => "İzni reddet",
                    _ => "İzni iptal et",
                });
        }
    }

    private static IResult Respond(HrResult result) =>
        result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });

    public sealed record EmployeeBody(
        string FullName, DateOnly HiredOn, long GrossSalary,
        Department Department = Department.Operations, string? Position = null,
        EmploymentType EmploymentType = EmploymentType.Indefinite, string? NationalId = null,
        string? SocialSecurityNo = null, DateOnly? BirthDate = null, Guid? DriverId = null,
        string? Phone = null, string? Email = null, int CarriedOverLeaveDays = 0);

    public sealed record TerminationBody(DateOnly On, string Reason);
    public sealed record NoteBody(string? Note = null);

    public sealed record LeaveBody(
        Guid EmployeeId, LeaveType Type, DateOnly StartsOn, DateOnly EndsOn,
        int? Days = null, string? Reason = null);
}
