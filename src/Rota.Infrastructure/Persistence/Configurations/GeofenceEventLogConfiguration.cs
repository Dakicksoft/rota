using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class GeofenceEventLogConfiguration : IEntityTypeConfiguration<GeofenceEventLog>
{
    public void Configure(EntityTypeBuilder<GeofenceEventLog> builder)
    {
        builder.ToTable("geofence_event_logs");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.GeofenceType).HasMaxLength(20).IsRequired();
        builder.Property(e => e.GeofenceName).HasMaxLength(256);
        builder.Property(e => e.EventType).HasMaxLength(20).IsRequired();
        builder.Property(e => e.OccurredAt).IsRequired();

        builder.HasIndex(e => e.CompanyId);
        builder.HasIndex(e => e.GeofenceId);
        builder.HasIndex(e => e.DriverId);
        builder.HasIndex(e => e.VehicleId);
        builder.HasIndex(e => e.OccurredAt);
    }
}
