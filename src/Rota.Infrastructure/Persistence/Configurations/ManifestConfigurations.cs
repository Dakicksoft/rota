using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ManifestConfiguration : IEntityTypeConfiguration<Manifest>
{
    public void Configure(EntityTypeBuilder<Manifest> builder)
    {
        builder.ToTable("manifests");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.InternalId).HasMaxLength(64);
        builder.Property(e => e.Status).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(2048);

        builder.HasIndex(e => new { e.CompanyId, e.Status });
        builder.HasIndex(e => e.DriverId);
    }
}

public sealed class ManifestStopConfiguration : IEntityTypeConfiguration<ManifestStop>
{
    public void Configure(EntityTypeBuilder<ManifestStop> builder)
    {
        builder.ToTable("manifest_stops");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.Status).HasMaxLength(32).IsRequired();
        builder.Property(e => e.StopType).HasMaxLength(16).IsRequired();

        builder.HasIndex(e => new { e.ManifestId, e.Sequence });
        builder.HasIndex(e => e.OrderId);
    }
}
