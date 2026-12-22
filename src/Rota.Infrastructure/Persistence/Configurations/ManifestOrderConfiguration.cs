using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ManifestOrderConfiguration : IEntityTypeConfiguration<ManifestOrder>
{
    public void Configure(EntityTypeBuilder<ManifestOrder> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();

        // Bir sipariş bir sefere yalnızca bir kez girer.
        builder.HasIndex(e => new { e.ManifestId, e.OrderId })
            .IsUnique()
            .HasFilter("deleted IS NULL");

        // "Bu sipariş hangi seferde" sorgusu sık — yük fiziksel olarak tek araçta olmalı.
        builder.HasIndex(e => e.OrderId);

        builder.Property(e => e.WeightKg).HasPrecision(18, 3);
        builder.Property(e => e.VolumeM3).HasPrecision(18, 4);
        builder.Property(e => e.Desi).HasPrecision(18, 3);
        builder.Property(e => e.ChargeableWeightKg).HasPrecision(18, 3);
        builder.Property(e => e.SharePercent).HasPrecision(6, 2);
        builder.Property(e => e.Notes).HasMaxLength(1024);
    }
}
