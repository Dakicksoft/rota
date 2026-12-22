using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class TripExpenseConfiguration : IEntityTypeConfiguration<TripExpense>
{
    public void Configure(EntityTypeBuilder<TripExpense> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(1024);

        // Kârlılık hesabı sefer başına gider toplar.
        builder.HasIndex(e => e.ManifestId);
        // "Sürücüye geri ödenecekler" listesi.
        builder.HasIndex(e => new { e.CompanyId, e.DriverId, e.IsReimbursable, e.IsReimbursed });
    }
}

public sealed class StandardCostConfiguration : IEntityTypeConfiguration<StandardCost>
{
    public void Configure(EntityTypeBuilder<StandardCost> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.OriginCity).HasMaxLength(128).IsRequired();
        builder.Property(e => e.DestinationCity).HasMaxLength(128).IsRequired();
        builder.Property(e => e.OriginCityKey).HasMaxLength(128).IsRequired();
        builder.Property(e => e.DestinationCityKey).HasMaxLength(128).IsRequired();
        builder.Property(e => e.BodyType).HasConversion<string>().HasMaxLength(32);
        builder.Property(e => e.StandardDistanceKm).HasPrecision(10, 2);
        builder.Property(e => e.StandardFuelLitres).HasPrecision(10, 2);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        // Güzergâh eşleştirmesi: şehir çifti + araç tipi. Aynı hat için araç tipi başına
        // tek kayıt olmalı, yoksa hangi standardın geçerli olduğu belirsizleşir.
        builder.HasIndex(e => new { e.CompanyId, e.OriginCityKey, e.DestinationCityKey, e.BodyType })
            .IsUnique()
            .HasFilter("deleted IS NULL");
    }
}
