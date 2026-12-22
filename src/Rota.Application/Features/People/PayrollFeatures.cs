using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.People;

namespace Rota.Application.Features.People;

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

// ── Parametreler ─────────────────────────────────────────────────────────────
public sealed record GetPayrollParametersQuery(int Year) : IRequest<PayrollParametersDto?>;

internal sealed class GetPayrollParametersHandler(IPayrollService payroll)
    : IRequestHandler<GetPayrollParametersQuery, PayrollParametersDto?>
{
    public async ValueTask<PayrollParametersDto?> Handle(
        GetPayrollParametersQuery request, CancellationToken cancellationToken)
    {
        var parameters = await payroll.ParametersAsync(request.Year, cancellationToken);

        return parameters is null ? null : new PayrollParametersDto(
            parameters.Year, parameters.MinimumWageGross, parameters.SgkEmployeeRate,
            parameters.UnemploymentEmployeeRate, parameters.SgkEmployerRate,
            parameters.UnemploymentEmployerRate, parameters.StampDutyRate,
            parameters.SgkCeilingMultiplier, parameters.SgkCeiling,
            parameters.ApplyMinimumWageExemption,
            parameters.TaxBrackets.Select(b => new TaxBracketDto(b.UpperLimit, b.Rate)).ToList());
    }
}

public sealed record SavePayrollParametersCommand(
    int Year, long MinimumWageGross, decimal SgkEmployeeRate, decimal UnemploymentEmployeeRate,
    decimal SgkEmployerRate, decimal UnemploymentEmployerRate, decimal StampDutyRate,
    List<TaxBracketDto> TaxBrackets, decimal SgkCeilingMultiplier = 7.5m,
    bool ApplyMinimumWageExemption = true) : IRequest<int>;

internal sealed class SavePayrollParametersHandler(IPayrollService payroll)
    : IRequestHandler<SavePayrollParametersCommand, int>
{
    public async ValueTask<int> Handle(
        SavePayrollParametersCommand request, CancellationToken cancellationToken)
    {
        var set = await payroll.SaveParametersAsync(
            request.Year, request.MinimumWageGross, request.SgkEmployeeRate,
            request.UnemploymentEmployeeRate, request.SgkEmployerRate,
            request.UnemploymentEmployerRate, request.StampDutyRate,
            request.TaxBrackets.Select(b => new TaxBracket(b.UpperLimit, b.Rate)).ToList(),
            request.SgkCeilingMultiplier, request.ApplyMinimumWageExemption, cancellationToken);

        return set.Year;
    }
}

// ── Dönem ────────────────────────────────────────────────────────────────────
public sealed record GetPayrollPeriodQuery(int Year, int Month) : IRequest<PayrollPeriodDto>;

internal sealed class GetPayrollPeriodHandler(IApplicationDbContext db, IPayrollService payroll)
    : IRequestHandler<GetPayrollPeriodQuery, PayrollPeriodDto>
{
    public async ValueTask<PayrollPeriodDto> Handle(
        GetPayrollPeriodQuery request, CancellationToken cancellationToken)
    {
        var parameters = await payroll.ParametersAsync(request.Year, cancellationToken);
        var slips = await payroll.ListAsync(request.Year, request.Month, cancellationToken);

        var names = await db.Employees.AsNoTracking()
            .Where(e => slips.Select(s => s.EmployeeId).Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.FullName, cancellationToken);

        return new PayrollPeriodDto(
            request.Year, request.Month, parameters is not null, slips.Count,
            slips.Sum(s => s.Gross), slips.Sum(s => s.NetPay), slips.Sum(s => s.EmployerCost),
            slips.Sum(s => s.TaxesPayable), slips.Sum(s => s.SocialSecurityPayable),
            slips.Select(s => new PayslipDto(
                s.Id, s.EmployeeId, names.GetValueOrDefault(s.EmployeeId, "—"), s.Year, s.Month,
                s.Gross, s.SgkEmployee, s.UnemploymentEmployee, s.IncomeTax, s.StampDuty,
                s.IncomeTaxExemption, s.NetPay, s.SgkEmployer, s.UnemploymentEmployer,
                s.EmployerCost, s.CumulativeTaxBase, s.Posted)).ToList());
    }
}

public sealed record RunPayrollCommand(int Year, int Month, bool Post = false)
    : IRequest<PayrollRunResult>;

internal sealed class RunPayrollHandler(IPayrollService payroll)
    : IRequestHandler<RunPayrollCommand, PayrollRunResult>
{
    public async ValueTask<PayrollRunResult> Handle(
        RunPayrollCommand request, CancellationToken cancellationToken) =>
        await payroll.RunAsync(request.Year, request.Month, request.Post, cancellationToken);
}
