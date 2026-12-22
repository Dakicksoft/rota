using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();
        builder.Property(e => e.FullName).HasMaxLength(256).IsRequired();
        builder.Property(e => e.NationalId).HasMaxLength(16);
        builder.Property(e => e.SocialSecurityNo).HasMaxLength(32);
        builder.Property(e => e.Position).HasMaxLength(128);
        builder.Property(e => e.Phone).HasMaxLength(32);
        builder.Property(e => e.Email).HasMaxLength(256);
        builder.Property(e => e.TerminationReason).HasMaxLength(512);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        builder.Property(e => e.Department).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.EmploymentType).HasConversion<string>().HasMaxLength(24).IsRequired();

        builder.HasIndex(e => new { e.CompanyId, e.Number }).IsUnique();

        // Aktif personel listesi ve bordro dönemi taraması.
        builder.HasIndex(e => new { e.CompanyId, e.TerminatedOn });
        builder.HasIndex(e => e.DriverId);
    }
}

public sealed class LeaveRequestConfiguration : IEntityTypeConfiguration<LeaveRequest>
{
    public void Configure(EntityTypeBuilder<LeaveRequest> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Reason).HasMaxLength(512);
        builder.Property(e => e.DecisionNote).HasMaxLength(512);

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();

        // Bakiye hesabı personelin tüm yıllık izinlerini okur.
        builder.HasIndex(e => new { e.EmployeeId, e.Type, e.Status });

        // "Bugün kim izinli" sorgusu tarih aralığını tarar.
        builder.HasIndex(e => new { e.CompanyId, e.StartsOn, e.EndsOn });
    }
}
