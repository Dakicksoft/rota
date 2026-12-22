using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Infrastructure.Persistence.Conversions;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> builder)
    {
        builder.Property(e => e.UnitType).HasConversion<string>().HasMaxLength(16).IsRequired();

        // Dorse envanteri ve çekici listesi bu alandan süzüyor.
        builder.HasIndex(e => new { e.CompanyId, e.UnitType });

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.PlateNumber).HasMaxLength(32);
        builder.Property(e => e.Make).HasMaxLength(128);
        builder.Property(e => e.Model).HasMaxLength(128);
        builder.Property(e => e.Vin).HasMaxLength(64);

        builder.Property(e => e.Status)
            .HasConversion(
                v => v.ToString(),
                v => (VehicleStatus)Enum.Parse(typeof(VehicleStatus), v))
            .IsRequired()
            .HasMaxLength(20);

        // Location: NetTopologySuite Point → PostGIS geometry(Point, 4326) (Npgsql spatial).
        builder.Property(e => e.Location);

        builder.Property(e => e.Skills).HasColumnType("jsonb");

        // Yük alanı (3D planlama). Ölçüler mm tam sayı; CargoBay/HasCargoBay hesaplanan
        // yardımcılar olduğundan tabloya yansıtılmaz.
        builder.Property(e => e.BodyType).HasConversion<string>().HasMaxLength(32);
        builder.Property(e => e.AxleProfile).HasJsonConversion().HasColumnType("jsonb");

        // Ekipman ve soğuk zincir (Adım 7)
        builder.Property(e => e.Equipment).HasConversion<string>().HasMaxLength(32);
        builder.Property(e => e.MinTemperatureC).HasPrecision(5, 1);
        builder.Property(e => e.MaxTemperatureC).HasPrecision(5, 1);

        // "Frigo araç ara" ve "şu ekipmana sahip araçlar" sorguları.
        builder.HasIndex(e => new { e.CompanyId, e.Equipment });
        builder.Ignore(e => e.CargoBay);
        builder.Ignore(e => e.HasCargoBay);
    }
}
