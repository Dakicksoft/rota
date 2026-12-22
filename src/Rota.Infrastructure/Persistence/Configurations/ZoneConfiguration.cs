using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ZoneConfiguration : IEntityTypeConfiguration<Zone>
{
    public void Configure(EntityTypeBuilder<Zone> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.ServiceAreaId).IsRequired();
        builder.HasIndex(e => e.ServiceAreaId);

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(1024);
        builder.Property(e => e.Color).HasMaxLength(32);
        builder.Property(e => e.StrokeColor).HasMaxLength(32);
        builder.Property(e => e.Status).HasMaxLength(32).IsRequired();

        // Border: NetTopologySuite Polygon → PostGIS geometry.
        builder.Property(e => e.Border);

        builder.HasOne<ServiceArea>()
            .WithMany()
            .HasForeignKey(e => e.ServiceAreaId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
