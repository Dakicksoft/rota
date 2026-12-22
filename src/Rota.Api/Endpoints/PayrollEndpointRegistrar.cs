using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Features.People;

namespace Rota.Api.Endpoints;

/// <summary>
/// Bordro uçları. Parametreler (SGK oranları, vergi dilimleri, asgari ücret) her yıl
/// değiştiği için koda gömülü değildir; buradan girilir.
/// </summary>
public sealed class PayrollEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/payroll").WithTags("payroll").RequireAuthorization();

        group.MapGet("/parameters/{year:int}", async (int year, ISender sender) =>
                await sender.Send(new GetPayrollParametersQuery(year)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.HrListEmployee)
            .Produces<PayrollParametersDto>()
            .WithSummary("Yılın bordro parametreleri");

        group.MapPost("/parameters", async (ParametersBody body, ISender sender) =>
                TypedResults.Ok(new { year = await sender.Send(new SavePayrollParametersCommand(
                    body.Year, body.MinimumWageGross, body.SgkEmployeeRate,
                    body.UnemploymentEmployeeRate, body.SgkEmployerRate,
                    body.UnemploymentEmployerRate, body.StampDutyRate, body.TaxBrackets,
                    body.SgkCeilingMultiplier, body.ApplyMinimumWageExemption)) }))
            .RequireAuthorization(Permissions.HrManageEmployee)
            .WithSummary("Yılın oranlarını ve vergi dilimlerini kaydet");

        group.MapGet("/periods/{year:int}/{month:int}", async (int year, int month, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetPayrollPeriodQuery(year, month))))
            .RequireAuthorization(Permissions.HrListEmployee)
            .Produces<PayrollPeriodDto>()
            .WithSummary("Dönemin bordroları ve toplamları");

        group.MapGet("/periods/{year:int}/{month:int}/preview", async (
                int year, int month, ISender sender) =>
                TypedResults.Ok(await sender.Send(new RunPayrollCommand(year, month))))
            .RequireAuthorization(Permissions.HrListEmployee)
            .Produces<PayrollRunResult>()
            .WithSummary("Bordro önizlemesi — kayıt yazmaz");

        group.MapPost("/periods/{year:int}/{month:int}/run", async (
                int year, int month, ISender sender) =>
                TypedResults.Ok(await sender.Send(new RunPayrollCommand(year, month, Post: true))))
            .RequireAuthorization(Permissions.HrManageEmployee)
            .Produces<PayrollRunResult>()
            .WithSummary("Dönemin bordrosunu üret ve muhasebeleştir");
    }

    public sealed record ParametersBody(
        int Year, long MinimumWageGross, decimal SgkEmployeeRate, decimal UnemploymentEmployeeRate,
        decimal SgkEmployerRate, decimal UnemploymentEmployerRate, decimal StampDutyRate,
        List<TaxBracketDto> TaxBrackets, decimal SgkCeilingMultiplier = 7.5m,
        bool ApplyMinimumWageExemption = true);
}
