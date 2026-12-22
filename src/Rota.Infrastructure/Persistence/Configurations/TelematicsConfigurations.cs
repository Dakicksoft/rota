using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class TemperatureReadingConfiguration : IEntityTypeConfiguration<TemperatureReading>
{
    public void Configure(EntityTypeBuilder<TemperatureReading> builder)
    {
        builder.Property(e => e.Source).HasMaxLength(64).IsRequired();

        // Sefer sıcaklık kaydı zaman sırasıyla okunur; kanıt çıktısı bu sorgu.
        builder.HasIndex(e => new { e.ManifestId, e.RecordedAt });
        builder.HasIndex(e => new { e.VehicleId, e.RecordedAt });
    }
}

public sealed class MaintenancePlanConfiguration : IEntityTypeConfiguration<MaintenancePlan>
{
    public void Configure(EntityTypeBuilder<MaintenancePlan> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(512);

        builder.HasIndex(e => new { e.CompanyId, e.IsActive });
        builder.HasIndex(e => e.VehicleId);
    }
}
