using Rota.Domain.Common;
using Rota.Domain.People;

namespace Rota.Domain.Entities;

/// <summary>İş sözleşmesinin türü.</summary>
public enum EmploymentType
{
    /// <summary>Belirsiz süreli.</summary>
    Indefinite = 0,

    /// <summary>Belirli süreli.</summary>
    FixedTerm = 1,

    /// <summary>Kısmi süreli.</summary>
    PartTime = 2,

    /// <summary>Mevsimlik.</summary>
    Seasonal = 3,
}

/// <summary>Personelin görev alanı.</summary>
public enum Department
{
    Operations = 0,
    Fleet = 1,
    Warehouse = 2,
    Finance = 3,
    Sales = 4,
    Administration = 5,
}

/// <summary>
/// Personel kartı.
///
/// <para><b>Neden ayrı varlık:</b> sürücü kaydı operasyonun ihtiyacını karşılıyor (kim
/// hangi araçta) ama işveren yükümlülüklerini taşımıyor. İzin hakkı, kıdem, SGK sicili
/// ve ücret sürücü kartına sığmaz; ofis personeli ise <see cref="Driver"/> hiç değildir.</para>
/// </summary>
public sealed class Employee : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Personel numarası (<c>PRS-0001</c>).</summary>
    public string Number { get; private set; } = null!;

    public string FullName { get; private set; } = null!;

    /// <summary>T.C. kimlik numarası — bordroda ve SGK bildiriminde zorunludur.</summary>
    public string? NationalId { get; private set; }

    /// <summary>SGK sicil numarası.</summary>
    public string? SocialSecurityNo { get; private set; }

    public DateOnly? BirthDate { get; private set; }

    public DateOnly HiredOn { get; private set; }

    /// <summary>İşten ayrılış; çalışmaya devam ediyorsa null.</summary>
    public DateOnly? TerminatedOn { get; private set; }

    public string? TerminationReason { get; private set; }

    public EmploymentType EmploymentType { get; private set; } = EmploymentType.Indefinite;
    public Department Department { get; private set; } = Department.Operations;
    public string? Position { get; private set; }

    /// <summary>Aylık brüt ücret (kuruş).</summary>
    public long GrossSalary { get; private set; }

    /// <summary>Personel aynı zamanda sürücüyse ilgili kayıt.</summary>
    public Guid? DriverId { get; private set; }

    /// <summary>Sisteme giriş yapan kullanıcı hesabı.</summary>
    public Guid? UserId { get; private set; }

    public string? Phone { get; private set; }
    public string? Email { get; private set; }

    /// <summary>Devreden izin — önceki sistemden aktarılan bakiye (gün).</summary>
    public int CarriedOverLeaveDays { get; private set; }

    public string? Notes { get; private set; }

    private Employee() { }

    public static Employee Create(
        string number, string fullName, DateOnly hiredOn, long grossSalary,
        Department department = Department.Operations, string? position = null,
        EmploymentType employmentType = EmploymentType.Indefinite, string? nationalId = null,
        string? socialSecurityNo = null, DateOnly? birthDate = null, Guid? driverId = null,
        Guid? userId = null, string? phone = null, string? email = null,
        int carriedOverLeaveDays = 0, string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        ArgumentOutOfRangeException.ThrowIfNegative(grossSalary);
        ArgumentOutOfRangeException.ThrowIfNegative(carriedOverLeaveDays);

        if (birthDate is { } birth && birth >= hiredOn)
            throw new ArgumentException("Doğum tarihi işe giriş tarihinden önce olmalı.", nameof(birthDate));

        return new Employee
        {
            PublicId = PublicIdGenerator.New("employee"),
            Number = number.Trim(),
            FullName = fullName.Trim(),
            HiredOn = hiredOn,
            GrossSalary = grossSalary,
            Department = department,
            Position = position?.Trim(),
            EmploymentType = employmentType,
            NationalId = Contact.NormalizeTaxNumber(nationalId),
            SocialSecurityNo = socialSecurityNo?.Trim(),
            BirthDate = birthDate,
            DriverId = driverId,
            UserId = userId,
            Phone = phone?.Trim(),
            Email = email?.Trim(),
            CarriedOverLeaveDays = carriedOverLeaveDays,
            Notes = notes?.Trim(),
        };
    }

    public void UpdateSalary(long grossSalary)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(grossSalary);
        GrossSalary = grossSalary;
    }

    public void UpdateAssignment(Department department, string? position, Guid? driverId)
    {
        Department = department;
        Position = position?.Trim();
        DriverId = driverId;
    }

    public bool Terminate(DateOnly on, string reason)
    {
        if (TerminatedOn is not null) return false;
        if (on < HiredOn) return false;

        TerminatedOn = on;
        TerminationReason = string.IsNullOrWhiteSpace(reason) ? "Gerekçe belirtilmedi." : reason.Trim();
        return true;
    }

    public bool IsActive => TerminatedOn is null;

    /// <summary>
    /// Verilen tarihte çalışıyor muydu — geçmiş dönem bordrosu ve izin hesabı için.
    /// </summary>
    public bool IsEmployedOn(DateOnly date) =>
        HiredOn <= date && (TerminatedOn is null || TerminatedOn >= date);

    /// <summary>
    /// İzin hesabının kesildiği tarih: ayrılmışsa ayrılış günü, çalışıyorsa verilen gün.
    /// Ayrılmış personelin izni sonsuza kadar birikmez.
    /// </summary>
    public DateOnly LeaveCutoff(DateOnly asOf) =>
        TerminatedOn is { } end && end < asOf ? end : asOf;

    /// <summary>Kıdem yılı.</summary>
    public int ServiceYears(DateOnly asOf) =>
        LeaveEntitlement.ServiceYears(HiredOn, LeaveCutoff(asOf));

    /// <summary>Bugüne kadar kazanılan toplam izin — devreden bakiye dahil.</summary>
    public int AccruedLeaveDays(DateOnly asOf) =>
        CarriedOverLeaveDays + LeaveEntitlement.AccruedDays(HiredOn, LeaveCutoff(asOf), BirthDate);

    /// <summary>Bu hizmet yılı için hak edilen izin günü.</summary>
    public int AnnualLeaveDays(DateOnly asOf) =>
        LeaveEntitlement.AnnualDays(HiredOn, LeaveCutoff(asOf), BirthDate);

    public static string Label(Department department) => department switch
    {
        Department.Operations => "Operasyon",
        Department.Fleet => "Filo",
        Department.Warehouse => "Depo",
        Department.Finance => "Muhasebe ve finans",
        Department.Sales => "Satış",
        Department.Administration => "İdari işler",
        _ => department.ToString(),
    };

    public static string Label(EmploymentType type) => type switch
    {
        EmploymentType.Indefinite => "Belirsiz süreli",
        EmploymentType.FixedTerm => "Belirli süreli",
        EmploymentType.PartTime => "Kısmi süreli",
        EmploymentType.Seasonal => "Mevsimlik",
        _ => type.ToString(),
    };
}
