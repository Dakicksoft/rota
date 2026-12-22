using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Personel ve izin ─────────────────────────────────────────────────────────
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

public sealed class HrClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/hr";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<HrOverviewDto?> GetOverviewAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<HrOverviewDto>($"{Root}/overview", ct);

    public async Task<List<EmployeeDto>?> GetEmployeesAsync(
        bool activeOnly = true, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<EmployeeDto>>(
            $"{Root}/employees?activeOnly={activeOnly.ToString().ToLowerInvariant()}", ct);

    public async Task<List<LeaveRequestDto>?> GetLeavesAsync(
        string? status = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<LeaveRequestDto>>(
            $"{Root}/leaves" + (string.IsNullOrWhiteSpace(status) ? "" : $"?status={status}"), ct);

    public async Task<bool> CreateEmployeeAsync(
        string fullName, DateOnly hiredOn, long grossSalary, string department,
        string? position, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/employees", new
        {
            fullName, hiredOn, grossSalary, department, position,
            employmentType = "Indefinite", nationalId = (string?)null,
            socialSecurityNo = (string?)null, birthDate = (DateOnly?)null,
            driverId = (Guid?)null, phone = (string?)null, email = (string?)null,
            carriedOverLeaveDays = 0,
        }, ct)).IsSuccessStatusCode;

    public Task<string?> RequestLeaveAsync(
        Guid employeeId, string type, DateOnly startsOn, DateOnly endsOn,
        string? reason, CancellationToken ct = default) =>
        PostAsync($"{Root}/leaves", new
        {
            employeeId, type, startsOn, endsOn, days = (int?)null, reason,
        }, ct);

    /// <summary>İşlem: approve | reject | cancel</summary>
    public Task<string?> ActOnLeaveAsync(
        Guid requestId, string action, string? note = null, CancellationToken ct = default) =>
        PostAsync($"{Root}/leaves/{requestId}/{action}", new { note }, ct);

    private async Task<string?> PostAsync(string url, object body, CancellationToken ct)
    {
        var response = await Http.PostAsJsonAsync(url, body, ct);
        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}

// ── Bordro ───────────────────────────────────────────────────────────────────
public sealed record TaxBracketDto(long? UpperLimit, decimal Rate);

public sealed record PayrollParametersDto(
    int Year, long MinimumWageGross, decimal SgkEmployeeRate, decimal UnemploymentEmployeeRate,
    decimal SgkEmployerRate, decimal UnemploymentEmployerRate, decimal StampDutyRate,
    decimal SgkCeilingMultiplier, long SgkCeiling, bool ApplyMinimumWageExemption,
    List<TaxBracketDto> TaxBrackets);

public sealed record PayslipDto(
    Guid Id, Guid EmployeeId, string EmployeeName, int Year, int Month,
    long Gross, long SgkEmployee, long UnemploymentEmployee, long IncomeTax, long StampDuty,
    long IncomeTaxExemption, long NetPay, long SgkEmployer, long UnemploymentEmployer,
    long EmployerCost, long CumulativeTaxBase, bool Posted);

public sealed record PayrollPeriodDto(
    int Year, int Month, bool HasParameters, int PayslipCount, long TotalGross,
    long TotalNet, long TotalEmployerCost, long TotalTaxes, long TotalSocialSecurity,
    List<PayslipDto> Payslips);

public sealed record PayrollCostLineDto(
    string AccountCode, string AccountLabel, int Headcount, long Cost);

public sealed record PayrollRunDto(
    int Year, int Month, int Processed, long TotalGross, long TotalNet,
    long TotalEmployerCost, List<string> Skipped, List<PayrollCostLineDto>? CostBreakdown);

public sealed class PayrollClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/payroll";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    /// <summary>Yılın parametreleri; tanımlı değilse null (404).</summary>
    public async Task<PayrollParametersDto?> GetParametersAsync(
        int year, CancellationToken ct = default)
    {
        var response = await Http.GetAsync($"{Root}/parameters/{year}", ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<PayrollParametersDto>(ct)
            : null;
    }

    public async Task<bool> SaveParametersAsync(
        int year, long minimumWageGross, decimal sgkEmployeeRate,
        decimal unemploymentEmployeeRate, decimal sgkEmployerRate,
        decimal unemploymentEmployerRate, decimal stampDutyRate,
        List<TaxBracketDto> brackets, decimal sgkCeilingMultiplier,
        bool applyMinimumWageExemption, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/parameters", new
        {
            year, minimumWageGross, sgkEmployeeRate, unemploymentEmployeeRate,
            sgkEmployerRate, unemploymentEmployerRate, stampDutyRate,
            taxBrackets = brackets, sgkCeilingMultiplier, applyMinimumWageExemption,
        }, ct)).IsSuccessStatusCode;

    public async Task<PayrollPeriodDto?> GetPeriodAsync(
        int year, int month, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PayrollPeriodDto>($"{Root}/periods/{year}/{month}", ct);

    public async Task<PayrollRunDto?> PreviewAsync(
        int year, int month, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PayrollRunDto>($"{Root}/periods/{year}/{month}/preview", ct);

    public async Task<PayrollRunDto?> RunAsync(
        int year, int month, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"{Root}/periods/{year}/{month}/run", null, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<PayrollRunDto>(ct)
            : null;
    }
}
