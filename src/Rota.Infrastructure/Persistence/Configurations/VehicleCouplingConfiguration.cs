using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class VehicleCouplingConfiguration : IEntityTypeConfiguration<VehicleCoupling>
{
    public void Configure(EntityTypeBuilder<VehicleCoupling> builder)
    {
        builder.Property(e => e.Notes).HasMaxLength(512);

        // Açık bağlantı sorgusu her bağlama/ayırma işleminde çalışıyor.
        builder.HasIndex(e => new { e.TractorId, e.DetachedAt });
        builder.HasIndex(e => new { e.TrailerId, e.DetachedAt });
        builder.HasIndex(e => e.ManifestId);
    }
}
