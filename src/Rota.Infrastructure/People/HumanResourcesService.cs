using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.People;

namespace Rota.Infrastructure.People;

/// <summary>
/// Personel kartı ve izin yönetimi. Hak hesabı <see cref="LeaveEntitlement"/> içinde;
/// burası kullanımı ve talepleri yönetir.
/// </summary>
public sealed class HumanResourcesService(
    IApplicationDbContext db, ICurrentUserAccessor currentUser,
    INumberSequenceService numbers, IDateTime dateTime)
    : IHumanResourcesService
{
    public async Task<Employee> CreateEmployeeAsync(
        string fullName, DateOnly hiredOn, long grossSalary,
        Department department = Department.Operations, string? position = null,
        EmploymentType employmentType = EmploymentType.Indefinite, string? nationalId = null,
        string? socialSecurityNo = null, DateOnly? birthDate = null, Guid? driverId = null,
        string? phone = null, string? email = null, int carriedOverLeaveDays = 0,
        CancellationToken ct = default)
    {
        var employee = Employee.Create(
            await NextNumberAsync(ct), fullName, hiredOn, grossSalary, department, position,
            employmentType, nationalId, socialSecurityNo, birthDate, driverId,
            currentUser.UserId, phone, email, carriedOverLeaveDays);

        db.Employees.Add(employee);
        await db.SaveChangesAsync(ct);

        return employee;
    }

    public async Task<HrResult> TerminateAsync(
        Guid employeeId, DateOnly on, string reason, CancellationToken ct = default)
    {
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId, ct);
        if (employee is null) return HrResult.Fail("Personel bulunamadı.");

        if (!employee.Terminate(on, reason))
            return HrResult.Fail(employee.IsActive
                ? "Ayrılış tarihi işe giriş tarihinden önce olamaz."
                : "Personel zaten ayrılmış.");

        await db.SaveChangesAsync(ct);
        return HrResult.Ok;
    }

    public async Task<LeaveBalance?> BalanceAsync(
        Guid employeeId, DateOnly? asOf = null, CancellationToken ct = default)
    {
        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId, ct);

        if (employee is null) return null;

        var requests = await db.LeaveRequests.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.Type == LeaveType.Annual)
            .ToListAsync(ct);

        return Build(employee, requests, asOf ?? Today());
    }

    public async Task<IReadOnlyList<LeaveBalance>> BalancesAsync(
        DateOnly? asOf = null, CancellationToken ct = default)
    {
        var date = asOf ?? Today();

        var employees = await db.Employees.AsNoTracking()
            .Where(e => e.TerminatedOn == null)
            .ToListAsync(ct);

        if (employees.Count == 0) return [];

        var ids = employees.Select(e => e.Id).ToList();

        var requests = await db.LeaveRequests.AsNoTracking()
            .Where(r => ids.Contains(r.EmployeeId) && r.Type == LeaveType.Annual)
            .ToListAsync(ct);

        return employees
            .Select(e => Build(e, requests.Where(r => r.EmployeeId == e.Id).ToList(), date))
            // Bakiyesi yüksek olan başta: kullandırılmayan izin işverenin yükümlülüğüdür.
            .OrderByDescending(b => b.Available)
            .ToList();
    }

    public async Task<(LeaveRequest? Request, string? Error)> RequestLeaveAsync(
        Guid employeeId, LeaveType type, DateOnly startsOn, DateOnly endsOn,
        int? days = null, string? reason = null, CancellationToken ct = default)
    {
        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId, ct);

        if (employee is null) return (null, "Personel bulunamadı.");
        if (!employee.IsActive) return (null, "Ayrılmış personele izin girilemez.");

        var existing = await db.LeaveRequests
            .Where(r => r.EmployeeId == employeeId
                        && (r.Status == LeaveStatus.Pending || r.Status == LeaveStatus.Approved))
            .ToListAsync(ct);

        // Aynı güne iki izin bakiyeyi iki kez düşürürdü.
        if (existing.Any(r => r.Overlaps(startsOn, endsOn)))
            return (null, "Bu tarihlerde zaten bir izin talebi var.");

        // Resmî tatile denk gelen gün izinden düşülmez (İş Kanunu 56); düşülürse çalışan
        // her bayramda birkaç gün izin hakkı kaybeder ve fark yıllar içinde birikir.
        var holidays = await HolidayMapAsync(startsOn, endsOn, ct);
        var requested = days ?? Rota.Domain.People.WorkingDays.BetweenRounded(startsOn, endsOn, holidays);
        if (requested <= 0) return (null, "İzin aralığında iş günü yok.");

        if (type == LeaveType.Annual)
        {
            var annual = existing.Where(r => r.Type == LeaveType.Annual).ToList();
            var balance = Build(employee, annual, Today());

            if (requested > balance.Available)
                return (null, $"Kullanılabilir izin {balance.Available} gün; {requested} gün talep edilemez.");
        }

        var request = LeaveRequest.Create(employeeId, type, startsOn, endsOn, requested, reason);

        db.LeaveRequests.Add(request);
        await db.SaveChangesAsync(ct);

        return (request, null);
    }

    public async Task<HrResult> ApproveLeaveAsync(
        Guid requestId, string? note = null, CancellationToken ct = default)
    {
        var request = await db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request is null) return HrResult.Fail("İzin talebi bulunamadı.");

        if (!request.Approve(currentUser.UserId ?? Guid.Empty, dateTime.Now, note))
            return HrResult.Fail(
                $"'{LeaveRequest.Label(request.Status)}' durumundaki talep onaylanamaz.");

        await db.SaveChangesAsync(ct);
        return HrResult.Ok;
    }

    public async Task<HrResult> RejectLeaveAsync(
        Guid requestId, string reason, CancellationToken ct = default)
    {
        var request = await db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request is null) return HrResult.Fail("İzin talebi bulunamadı.");

        if (!request.Reject(currentUser.UserId ?? Guid.Empty, dateTime.Now, reason))
            return HrResult.Fail(
                $"'{LeaveRequest.Label(request.Status)}' durumundaki talep reddedilemez.");

        await db.SaveChangesAsync(ct);
        return HrResult.Ok;
    }

    public async Task<HrResult> CancelLeaveAsync(Guid requestId, CancellationToken ct = default)
    {
        var request = await db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request is null) return HrResult.Fail("İzin talebi bulunamadı.");

        if (!request.Cancel(Today()))
            return HrResult.Fail("Başlamış ya da sonuçlanmış izin iptal edilemez.");

        await db.SaveChangesAsync(ct);
        return HrResult.Ok;
    }

    public async Task<IReadOnlyList<Guid>> OnLeaveAsync(
        DateOnly date, CancellationToken ct = default)
    {
        var requests = await db.LeaveRequests.AsNoTracking()
            .Where(r => r.Status == LeaveStatus.Approved && r.StartsOn <= date && r.EndsOn >= date)
            .Select(r => r.EmployeeId)
            .Distinct()
            .ToListAsync(ct);

        return requests;
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    private static LeaveBalance Build(
        Employee employee, IReadOnlyList<LeaveRequest> annualRequests, DateOnly asOf)
    {
        var cutoff = employee.LeaveCutoff(asOf);

        return new LeaveBalance(
            employee.Id, employee.FullName, employee.ServiceYears(asOf),
            employee.AnnualLeaveDays(asOf), employee.AccruedLeaveDays(asOf),
            annualRequests.Where(r => r.Status == LeaveStatus.Approved).Sum(r => r.Days),
            annualRequests.Where(r => r.Status == LeaveStatus.Pending).Sum(r => r.Days),
            LeaveEntitlement.NextAccrualOn(employee.HiredOn, cutoff));
    }

    /// <summary>
    /// Hafta içi gün sayısı. Resmî tatiller takvim tablosu gerektirdiği için burada
    /// sayılmaz — çağıran gün sayısını açıkça verebilir.
    /// </summary>
    /// <summary>Aralıktaki resmî tatiller: tarih → yarım gün mü.</summary>
    private async Task<Dictionary<DateOnly, bool>> HolidayMapAsync(
        DateOnly startsOn, DateOnly endsOn, CancellationToken ct) =>
        await db.PublicHolidays.AsNoTracking()
            .Where(h => h.Date >= startsOn && h.Date <= endsOn)
            .ToDictionaryAsync(h => h.Date, h => h.IsHalfDay, ct);

    private DateOnly Today() => DateOnly.FromDateTime(dateTime.Now);

    private async Task<string> NextNumberAsync(CancellationToken ct) =>
        DocumentNumbers.Employee(await numbers.NextAsync(NumberSequenceKinds.Employee, ct: ct));
}
