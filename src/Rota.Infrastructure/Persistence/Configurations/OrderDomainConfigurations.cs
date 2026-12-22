using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.InternalId).HasMaxLength(64);
        builder.Property(e => e.Type).HasMaxLength(64).IsRequired();
        builder.Property(e => e.Status).HasMaxLength(64).IsRequired();
        builder.Property(e => e.CustomerType).HasMaxLength(32);
        builder.Property(e => e.FacilitatorType).HasMaxLength(32);
        builder.Property(e => e.PodMethod).HasMaxLength(32);
        builder.Property(e => e.Notes).HasMaxLength(2048);
        builder.Property(e => e.Meta).HasColumnType("jsonb");

        builder.HasIndex(e => new { e.CompanyId, e.Status });
        builder.HasIndex(e => e.PayloadId);
        builder.HasIndex(e => e.DriverAssignedId);
        builder.HasIndex(e => e.ScheduledAt);
    }
}

public sealed class PayloadConfiguration : IEntityTypeConfiguration<Payload>
{
    public void Configure(EntityTypeBuilder<Payload> builder)
    {
        builder.ToTable("payloads");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Type).HasMaxLength(64);
        builder.Property(e => e.CodCurrency).HasMaxLength(3);
        builder.Property(e => e.CodPaymentMethod).HasMaxLength(64);
        builder.Property(e => e.PaymentMethod).HasMaxLength(64);
        builder.Property(e => e.Meta).HasColumnType("jsonb");
    
        // Ekipman ve soğuk zincir gereksinimi (Adım 7)
        builder.Property(e => e.RequiredEquipment).HasConversion<string>().HasMaxLength(32);
        builder.Property(e => e.TemperatureRegime).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.MinTemperatureC).HasPrecision(5, 1);
        builder.Property(e => e.MaxTemperatureC).HasPrecision(5, 1);
}
}

public sealed class ParcelConfiguration : IEntityTypeConfiguration<Parcel>
{
    public void Configure(EntityTypeBuilder<Parcel> builder)
    {
        builder.ToTable("parcels");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Type).HasMaxLength(64);
        builder.Property(e => e.Description).HasMaxLength(1024);
        builder.Property(e => e.Sku).HasMaxLength(128);
        builder.Property(e => e.Barcode).HasMaxLength(128);
        builder.Property(e => e.QrCode).HasMaxLength(256);
        builder.Property(e => e.WeightUnit).HasMaxLength(16);
        builder.Property(e => e.DimensionsUnit).HasMaxLength(16);
        builder.Property(e => e.Currency).HasMaxLength(3);
        builder.Property(e => e.Meta).HasColumnType("jsonb");

        builder.HasIndex(e => e.PayloadId);
    }
}

public sealed class WaypointConfiguration : IEntityTypeConfiguration<Waypoint>
{
    public void Configure(EntityTypeBuilder<Waypoint> builder)
    {
        builder.ToTable("waypoints");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Type).HasMaxLength(32);
        builder.Property(e => e.PodMethod).HasMaxLength(32);
        builder.Property(e => e.Notes).HasMaxLength(1024);
        builder.Property(e => e.Status).HasMaxLength(32).IsRequired();

        builder.HasIndex(e => new { e.PayloadId, e.Sequence });
    }
}
