using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class PlaceConfiguration : IEntityTypeConfiguration<Place>
{
    public void Configure(EntityTypeBuilder<Place> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Street1).HasMaxLength(256);
        builder.Property(e => e.Street2).HasMaxLength(256);
        builder.Property(e => e.Neighborhood).HasMaxLength(128);
        builder.Property(e => e.District).HasMaxLength(128);
        builder.Property(e => e.City).HasMaxLength(128);
        builder.Property(e => e.Province).HasMaxLength(128);
        builder.Property(e => e.PostalCode).HasMaxLength(20);
        builder.Property(e => e.Building).HasMaxLength(128);
        builder.Property(e => e.Country).HasMaxLength(2);
        builder.Property(e => e.SecurityAccessCode).HasMaxLength(64);
        builder.Property(e => e.Phone).HasMaxLength(32);
        builder.Property(e => e.Type).HasMaxLength(64);

        // Location: NetTopologySuite Point → PostGIS geometry (Npgsql spatial).
        builder.Property(e => e.Location);
    }
}
