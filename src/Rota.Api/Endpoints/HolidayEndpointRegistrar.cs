using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Resmî tatil takvimi, işten ayrılış hesabı ve MUHSGK veri seti uçları.
/// </summary>
public sealed class HolidayEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var holidays = routes.MapGroup("/int/v1/hr/holidays").WithTags("holidays").RequireAuthorization();

        holidays.MapGet("/{year:int}", async (int year, IHolidayService service, CancellationToken ct) =>
                TypedResults.Ok((await service.ListAsync(year, ct)).Select(Map).ToList()))
            .RequireAuthorization(Permissions.HrListEmployee)
            .Produces<List<HolidayDto>>()
            .WithSummary("Yılın resmî tatilleri");

        holidays.MapPost("/{year:int}/seed", async (int year, IHolidayService service, CancellationToken ct) =>
                TypedResults.Ok(new { added = await service.SeedNationalAsync(year, ct) }))
            .RequireAuthorization(Permissions.HrManageEmployee)
            .WithSummary("Sabit ulusal bayramları kur — dinî bayramlar elle girilir");

        holidays.MapPut("/", async (HolidayBody body, IHolidayService service, CancellationToken ct) =>
                TypedResults.Ok(Map(await service.UpsertAsync(
                    body.Date, body.Name, body.Kind, body.IsHalfDay, ct))))
            .RequireAuthorization(Permissions.HrManageEmployee)
            .Produces<HolidayDto>()
            .WithSummary("Tatil ekle ya da güncelle");

        holidays.MapDelete("/{id:guid}", async (Guid id, IHolidayService service, CancellationToken ct) =>
                await service.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.HrManageEmployee)
            .WithSummary("Tatili sil");

        holidays.MapGet("/working-days", async (
                DateOnly from, DateOnly to, IHolidayService service, CancellationToken ct) =>
                TypedResults.Ok(new { days = await service.WorkingDaysAsync(from, to, ct) }))
            .RequireAuthorization(Permissions.HrListEmployee)
            .WithSummary("Aralıktaki iş günü sayısı (hafta sonu ve tatiller düşülmüş)");

        var termination = routes.MapGroup("/int/v1/hr").WithTags("termination").RequireAuthorization();

        termination.MapGet("/employees/{employeeId:guid}/termination", async (
                Guid employeeId, DateOnly on, ITerminationService service,
                CancellationToken ct, long monthlyBenefits = 0, bool payNotice = true) =>
                await service.PreviewAsync(employeeId, on, monthlyBenefits, payNotice, ct) is { } dto
                    ? Results.Ok(dto)
                    : Results.NotFound(new { error = "Personel ya da yılın bordro parametresi bulunamadı." }))
            .RequireAuthorization(Permissions.HrListEmployee)
            .Produces<TerminationSettlement>()
            .WithSummary("Kıdem, ihbar ve kullanılmayan izin hesabı — kayıt yazmaz");

        termination.MapGet("/muhsgk/{year:int}/{month:int}", async (
                int year, int month, ITerminationService service, CancellationToken ct) =>
                await service.BuildMuhsgkAsync(year, month, ct) is { } declaration
                    ? Results.Ok(new
                    {
                        declaration.Year, declaration.Month, declaration.Headcount,
                        declaration.TotalDays, declaration.TotalEarningsBase,
                        declaration.TotalWithholdingTax, declaration.TotalPremium,
                        Errors = declaration.Validate(),
                    })
                    : Results.NotFound(new { error = "Dönemde bordro bulunamadı." }))
            .RequireAuthorization(Permissions.HrListEmployee)
            .WithSummary("MUHSGK veri seti özeti ve eksik denetimi");

        termination.MapGet("/muhsgk/{year:int}/{month:int}/csv", async (
                int year, int month, ITerminationService service, CancellationToken ct) =>
                await service.BuildMuhsgkAsync(year, month, ct) is { } declaration
                    ? Results.File(
                        System.Text.Encoding.UTF8.GetBytes(declaration.ToCsv()),
                        "text/csv; charset=utf-8", $"muhsgk-{year}-{month:00}.csv")
                    : Results.NotFound())
            .RequireAuthorization(Permissions.HrListEmployee)
            .WithSummary("MUHSGK veri setini CSV olarak indir");
    }

    private static HolidayDto Map(PublicHoliday h) =>
        new(h.Id, h.Date, h.Name, h.Kind.ToString(), PublicHoliday.Label(h.Kind), h.IsHalfDay);

    public sealed record HolidayDto(
        Guid Id, DateOnly Date, string Name, string Kind, string KindLabel, bool IsHalfDay);

    public sealed record HolidayBody(
        DateOnly Date, string Name, HolidayKind Kind = HolidayKind.Religious, bool IsHalfDay = false);
}
