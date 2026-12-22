using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class PositionConfiguration : IEntityTypeConfiguration<Position>
{
    public void Configure(EntityTypeBuilder<Position> builder)
    {
        builder.ToTable("positions");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.SubjectType).HasMaxLength(20).IsRequired();
        builder.Property(e => e.RecordedAt).IsRequired();

        // Coordinates: NetTopologySuite Point → PostGIS geometry.
        builder.Property(e => e.Coordinates).IsRequired();

        // Yüksek hacimli akış: özneye göre zaman sıralı sorgular için bileşik indeks.
        builder.HasIndex(e => new { e.SubjectType, e.SubjectId, e.RecordedAt });
        builder.HasIndex(e => e.OrderId);
    }
}
