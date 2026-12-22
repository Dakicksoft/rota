using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.People;

public sealed record EmployeeDto(
    Guid Id, string PublicId, string Number, string FullName, string? Position,
    string Department, string DepartmentLabel, string EmploymentType, string EmploymentTypeLabel,
    DateOnly HiredOn, DateOnly? TerminatedOn, int ServiceYears, long GrossSalary,
    Guid? DriverId, string? Phone, string? Email, bool IsActive,
    int AnnualLeaveDays, int AccruedLeaveDays);

public sealed record LeaveBalanceDto(
    Guid EmployeeId, string FullName, int ServiceYears, int AnnualDays,
    int Accrued, int Used, int Pending, int Available, int Remaining, DateOnly NextAccrualOn);

public sealed record LeaveRequestDto(
    Guid Id, Guid EmployeeId, string EmployeeName, string Type, string TypeLabel,
    DateOnly StartsOn, DateOnly EndsOn, int Days, string Status, string StatusLabel,
    string? Reason, string? DecisionNote, DateTime? DecidedAt);

public sealed record HrOverviewDto(
    int ActiveCount, int PendingLeaveCount, int OnLeaveToday, long MonthlyPayrollCost,
    List<LeaveBalanceDto> Balances);

// ── Personel ─────────────────────────────────────────────────────────────────
public sealed record GetEmployeesQuery(bool ActiveOnly = true, Department? Department = null)
    : IRequest<IReadOnlyList<EmployeeDto>>;

internal sealed class GetEmployeesHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetEmployeesQuery, IReadOnlyList<EmployeeDto>>
{
    public async ValueTask<IReadOnlyList<EmployeeDto>> Handle(
        GetEmployeesQuery request, CancellationToken cancellationToken)
    {
        var query = db.Employees.AsNoTracking();
        if (request.ActiveOnly) query = query.Where(e => e.TerminatedOn == null);
        if (request.Department is { } department) query = query.Where(e => e.Department == department);

        var employees = await query.OrderBy(e => e.FullName).ToListAsync(cancellationToken);
        var today = DateOnly.FromDateTime(dateTime.Now);

        return employees.Select(e => new EmployeeDto(
            e.Id, e.PublicId, e.Number, e.FullName, e.Position,
            e.Department.ToString(), Employee.Label(e.Department),
            e.EmploymentType.ToString(), Employee.Label(e.EmploymentType),
            e.HiredOn, e.TerminatedOn, e.ServiceYears(today), e.GrossSalary,
            e.DriverId, e.Phone, e.Email, e.IsActive,
            e.AnnualLeaveDays(today), e.AccruedLeaveDays(today))).ToList();
    }
}

public sealed record CreateEmployeeCommand(
    string FullName, DateOnly HiredOn, long GrossSalary,
    Department Department = Department.Operations, string? Position = null,
    EmploymentType EmploymentType = EmploymentType.Indefinite, string? NationalId = null,
    string? SocialSecurityNo = null, DateOnly? BirthDate = null, Guid? DriverId = null,
    string? Phone = null, string? Email = null, int CarriedOverLeaveDays = 0) : IRequest<Guid>;

internal sealed class CreateEmployeeHandler(IHumanResourcesService hr)
    : IRequestHandler<CreateEmployeeCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateEmployeeCommand request, CancellationToken cancellationToken)
    {
        var employee = await hr.CreateEmployeeAsync(
            request.FullName, request.HiredOn, request.GrossSalary, request.Department,
            request.Position, request.EmploymentType, request.NationalId,
            request.SocialSecurityNo, request.BirthDate, request.DriverId, request.Phone,
            request.Email, request.CarriedOverLeaveDays, cancellationToken);

        return employee.Id;
    }
}

public sealed record TerminateEmployeeCommand(Guid EmployeeId, DateOnly On, string Reason)
    : IRequest<HrResult>;

internal sealed class TerminateEmployeeHandler(IHumanResourcesService hr)
    : IRequestHandler<TerminateEmployeeCommand, HrResult>
{
    public async ValueTask<HrResult> Handle(
        TerminateEmployeeCommand request, CancellationToken cancellationToken) =>
        await hr.TerminateAsync(request.EmployeeId, request.On, request.Reason, cancellationToken);
}

// ── İzin ─────────────────────────────────────────────────────────────────────
public sealed record GetLeaveRequestsQuery(LeaveStatus? Status = null, Guid? EmployeeId = null)
    : IRequest<IReadOnlyList<LeaveRequestDto>>;

internal sealed class GetLeaveRequestsHandler(IApplicationDbContext db)
    : IRequestHandler<GetLeaveRequestsQuery, IReadOnlyList<LeaveRequestDto>>
{
    public async ValueTask<IReadOnlyList<LeaveRequestDto>> Handle(
        GetLeaveRequestsQuery request, CancellationToken cancellationToken)
    {
        var query = db.LeaveRequests.AsNoTracking();
        if (request.Status is { } status) query = query.Where(r => r.Status == status);
        if (request.EmployeeId is { } id) query = query.Where(r => r.EmployeeId == id);

        var requests = await query
            .OrderByDescending(r => r.StartsOn)
            .ToListAsync(cancellationToken);

        if (requests.Count == 0) return [];

        var employeeIds = requests.Select(r => r.EmployeeId).Distinct().ToList();

        var names = await db.Employees.AsNoTracking()
            .Where(e => employeeIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.FullName, cancellationToken);

        return requests.Select(r => new LeaveRequestDto(
            r.Id, r.EmployeeId, names.GetValueOrDefault(r.EmployeeId, "—"),
            r.Type.ToString(), LeaveRequest.Label(r.Type), r.StartsOn, r.EndsOn, r.Days,
            r.Status.ToString(), LeaveRequest.Label(r.Status), r.Reason, r.DecisionNote,
            r.DecidedAt)).ToList();
    }
}

public sealed record RequestLeaveCommand(
    Guid EmployeeId, LeaveType Type, DateOnly StartsOn, DateOnly EndsOn,
    int? Days = null, string? Reason = null) : IRequest<HrResult>;

internal sealed class RequestLeaveHandler(IHumanResourcesService hr)
    : IRequestHandler<RequestLeaveCommand, HrResult>
{
    public async ValueTask<HrResult> Handle(RequestLeaveCommand request, CancellationToken cancellationToken)
    {
        var (created, error) = await hr.RequestLeaveAsync(
            request.EmployeeId, request.Type, request.StartsOn, request.EndsOn,
            request.Days, request.Reason, cancellationToken);

        return created is null ? HrResult.Fail(error ?? "İzin talebi oluşturulamadı.") : HrResult.Ok;
    }
}

public sealed record LeaveActionCommand(Guid RequestId, string Action, string? Note = null)
    : IRequest<HrResult>;

internal sealed class LeaveActionHandler(IHumanResourcesService hr)
    : IRequestHandler<LeaveActionCommand, HrResult>
{
    public async ValueTask<HrResult> Handle(LeaveActionCommand request, CancellationToken cancellationToken) =>
        request.Action.ToLowerInvariant() switch
        {
            "approve" => await hr.ApproveLeaveAsync(request.RequestId, request.Note, cancellationToken),
            "reject" => await hr.RejectLeaveAsync(request.RequestId, request.Note ?? "", cancellationToken),
            "cancel" => await hr.CancelLeaveAsync(request.RequestId, cancellationToken),
            _ => HrResult.Fail($"Bilinmeyen işlem: {request.Action}"),
        };
}

// ── Pano ─────────────────────────────────────────────────────────────────────
public sealed record GetHrOverviewQuery : IRequest<HrOverviewDto>;

internal sealed class GetHrOverviewHandler(
    IApplicationDbContext db, IHumanResourcesService hr, IDateTime dateTime)
    : IRequestHandler<GetHrOverviewQuery, HrOverviewDto>
{
    public async ValueTask<HrOverviewDto> Handle(
        GetHrOverviewQuery request, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(dateTime.Now);

        var balances = await hr.BalancesAsync(today, cancellationToken);
        var onLeave = await hr.OnLeaveAsync(today, cancellationToken);

        var pending = await db.LeaveRequests.AsNoTracking()
            .CountAsync(r => r.Status == LeaveStatus.Pending, cancellationToken);

        var payroll = await db.Employees.AsNoTracking()
            .Where(e => e.TerminatedOn == null)
            .SumAsync(e => (long?)e.GrossSalary, cancellationToken) ?? 0;

        return new HrOverviewDto(
            balances.Count, pending, onLeave.Count, payroll,
            balances.Select(b => new LeaveBalanceDto(
                b.EmployeeId, b.FullName, b.ServiceYears, b.AnnualDays, b.Accrued,
                b.Used, b.Pending, b.Available, b.Remaining, b.NextAccrualOn)).ToList());
    }
}
