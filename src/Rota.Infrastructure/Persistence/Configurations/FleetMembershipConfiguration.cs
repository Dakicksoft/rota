using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class FleetDriverConfiguration : IEntityTypeConfiguration<FleetDriver>
{
    public void Configure(EntityTypeBuilder<FleetDriver> builder)
    {
        builder.ToTable("fleet_drivers");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => new { e.FleetId, e.DriverId }).IsUnique();
        builder.HasIndex(e => e.DriverId);
    }
}

public sealed class FleetVehicleConfiguration : IEntityTypeConfiguration<FleetVehicle>
{
    public void Configure(EntityTypeBuilder<FleetVehicle> builder)
    {
        builder.ToTable("fleet_vehicles");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => new { e.FleetId, e.VehicleId }).IsUnique();
        builder.HasIndex(e => e.VehicleId);
    }
}
