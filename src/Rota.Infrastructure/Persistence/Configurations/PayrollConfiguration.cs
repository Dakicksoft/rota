using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class PayrollParameterSetConfiguration : IEntityTypeConfiguration<PayrollParameterSet>
{
    public void Configure(EntityTypeBuilder<PayrollParameterSet> builder)
    {
        builder.Property(e => e.Notes).HasMaxLength(1024);

        foreach (var rate in new[]
                 {
                     nameof(PayrollParameterSet.SgkEmployeeRate),
                     nameof(PayrollParameterSet.UnemploymentEmployeeRate),
                     nameof(PayrollParameterSet.SgkEmployerRate),
                     nameof(PayrollParameterSet.UnemploymentEmployerRate),
                     nameof(PayrollParameterSet.StampDutyRate),
                     nameof(PayrollParameterSet.SgkCeilingMultiplier),
                 })
            builder.Property(rate).HasPrecision(9, 6);

        builder.HasIndex(e => new { e.CompanyId, e.Year }).IsUnique();
    }
}

public sealed class PayrollTaxBracketConfiguration : IEntityTypeConfiguration<PayrollTaxBracket>
{
    public void Configure(EntityTypeBuilder<PayrollTaxBracket> builder)
    {
        builder.Property(e => e.Rate).HasPrecision(9, 6);
        builder.HasIndex(e => new { e.CompanyId, e.Year, e.Sequence }).IsUnique();
    }
}

public sealed class PayslipConfiguration : IEntityTypeConfiguration<Payslip>
{
    public void Configure(EntityTypeBuilder<Payslip> builder)
    {
        // Aynı personel için aynı dönem tek bordro; mükerrer üretim veritabanında da engellenir.
        builder.HasIndex(e => new { e.EmployeeId, e.Year, e.Month }).IsUnique();
        builder.HasIndex(e => new { e.CompanyId, e.Year, e.Month });
    }
}
