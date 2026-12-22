using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class FleetConfiguration : IEntityTypeConfiguration<Fleet>
{
    public void Configure(EntityTypeBuilder<Fleet> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Task).HasMaxLength(256);
        builder.Property(e => e.Status).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Color).HasMaxLength(32);

        builder.HasIndex(e => e.ParentFleetId);
    }
}
