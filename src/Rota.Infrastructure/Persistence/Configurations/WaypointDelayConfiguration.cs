using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class WaypointDelayConfiguration : IEntityTypeConfiguration<WaypointDelay>
{
    public void Configure(EntityTypeBuilder<WaypointDelay> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        // Durak başına tek gecikme kaydı — yeniden değerlendirme mükerrer satır üretmesin.
        builder.HasIndex(e => e.WaypointId).IsUnique().HasFilter("deleted IS NULL");
        builder.HasIndex(e => e.OrderId);

        builder.Property(e => e.Reason).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.FaultParty).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(1024);

        // Performans raporu kusur dağılımını dönem bazında sorguluyor.
        builder.HasIndex(e => new { e.CompanyId, e.FaultParty, e.DeterminedAt });
    }
}
