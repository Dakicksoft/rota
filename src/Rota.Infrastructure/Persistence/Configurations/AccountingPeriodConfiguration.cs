using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class AccountingPeriodConfiguration : IEntityTypeConfiguration<AccountingPeriod>
{
    public void Configure(EntityTypeBuilder<AccountingPeriod> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.ClosedBy).HasMaxLength(64);
        builder.Property(e => e.LockedBy).HasMaxLength(64);
        builder.Property(e => e.ReopenedBy).HasMaxLength(64);
        builder.Property(e => e.ReopenReason).HasMaxLength(512);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        // Bir şirketin bir ayı tek satırdır. Mükerrer satır iki farklı kilit durumu demek
        // olurdu ve hangisinin geçerli olduğu sorgunun sırasına kalırdı.
        builder.HasIndex(e => new { e.CompanyId, e.Year, e.Month }).IsUnique();

        // Her yevmiye kaydı bu tabloya (yıl, ay) ile soruyor.
        builder.HasIndex(e => new { e.CompanyId, e.Status });
    }
}
