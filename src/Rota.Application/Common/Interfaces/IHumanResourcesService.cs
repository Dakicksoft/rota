using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>İşlemin sonucu; başarısızsa gerekçesi.</summary>
public sealed record HrResult(bool Success, string? Error = null)
{
    public static HrResult Ok { get; } = new(true);
    public static HrResult Fail(string error) => new(false, error);
}

/// <summary>Bir personelin izin bakiyesi.</summary>
/// <param name="Accrued">Kıdeme göre bugüne kadar hak edilen (gün).</param>
/// <param name="Used">Onaylanmış yıllık izinlerde kullanılan (gün).</param>
/// <param name="Pending">Onay bekleyen yıllık izin (gün).</param>
public sealed record LeaveBalance(
    Guid EmployeeId, string FullName, int ServiceYears, int AnnualDays,
    int Accrued, int Used, int Pending, DateOnly NextAccrualOn)
{
    /// <summary>Kullanılabilir bakiye — bekleyen talepler düşülmüş hâliyle.</summary>
    public int Available => Accrued - Used - Pending;

    /// <summary>Bekleyenler hariç kalan.</summary>
    public int Remaining => Accrued - Used;
}

/// <summary>
/// Personel ve izin yönetimi.
///
/// <para><b>Neden servis:</b> izin bakiyesi tek bir sütunda tutulamaz — kıdem her yıl
/// dönümünde yeni hak doğurur, kullanım onaylanmış taleplerden gelir. Bakiyeyi
/// saklamak yerine hesaplamak, geçmişe dönük düzeltmelerin (ayrılış tarihi değişti,
/// izin iptal edildi) kendiliğinden yansımasını sağlar.</para>
/// </summary>
public interface IHumanResourcesService
{
    Task<Employee> CreateEmployeeAsync(
        string fullName, DateOnly hiredOn, long grossSalary,
        Department department = Department.Operations, string? position = null,
        EmploymentType employmentType = EmploymentType.Indefinite, string? nationalId = null,
        string? socialSecurityNo = null, DateOnly? birthDate = null, Guid? driverId = null,
        string? phone = null, string? email = null, int carriedOverLeaveDays = 0,
        CancellationToken ct = default);

    Task<HrResult> TerminateAsync(
        Guid employeeId, DateOnly on, string reason, CancellationToken ct = default);

    /// <summary>Bir personelin izin bakiyesi; personel yoksa null.</summary>
    Task<LeaveBalance?> BalanceAsync(
        Guid employeeId, DateOnly? asOf = null, CancellationToken ct = default);

    /// <summary>Tüm çalışanların bakiyesi — bakiyesi en yüksek olan başta.</summary>
    Task<IReadOnlyList<LeaveBalance>> BalancesAsync(
        DateOnly? asOf = null, CancellationToken ct = default);

    /// <summary>
    /// İzin talebi oluşturur. Yıllık izinde bakiye kontrol edilir ve çakışan talep
    /// reddedilir; aynı güne iki izin girmek bakiyeyi iki kez düşürürdü.
    /// </summary>
    Task<(LeaveRequest? Request, string? Error)> RequestLeaveAsync(
        Guid employeeId, LeaveType type, DateOnly startsOn, DateOnly endsOn,
        int? days = null, string? reason = null, CancellationToken ct = default);

    Task<HrResult> ApproveLeaveAsync(Guid requestId, string? note = null, CancellationToken ct = default);
    Task<HrResult> RejectLeaveAsync(Guid requestId, string reason, CancellationToken ct = default);
    Task<HrResult> CancelLeaveAsync(Guid requestId, CancellationToken ct = default);

    /// <summary>Verilen gün izinli olan personel — sefer atamasında sorulur.</summary>
    Task<IReadOnlyList<Guid>> OnLeaveAsync(DateOnly date, CancellationToken ct = default);
}
