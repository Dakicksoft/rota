using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class FixedAssetConfiguration : IEntityTypeConfiguration<FixedAsset>
{
    public void Configure(EntityTypeBuilder<FixedAsset> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.SerialNumber).HasMaxLength(64);
        builder.Property(e => e.Location).HasMaxLength(128);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        builder.Property(e => e.Class).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.Method).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(24).IsRequired();

        builder.HasIndex(e => new { e.CompanyId, e.Number }).IsUnique();

        // Aylık amortisman koşusu aktif kıymetleri tarar.
        builder.HasIndex(e => new { e.CompanyId, e.Status });
        builder.HasIndex(e => e.VehicleId);
    }
}

public sealed class DepreciationEntryConfiguration : IEntityTypeConfiguration<DepreciationEntry>
{
    public void Configure(EntityTypeBuilder<DepreciationEntry> builder)
    {
        // Aynı kıymet için aynı dönem tek satır: mükerrer tahakkuk veritabanı düzeyinde
        // de engellenir, kod düzeyindeki kontrol tek savunma hattı olmasın.
        builder.HasIndex(e => new { e.AssetId, e.Year, e.Month }).IsUnique();
        builder.HasIndex(e => new { e.CompanyId, e.Year, e.Month });
    }
}
