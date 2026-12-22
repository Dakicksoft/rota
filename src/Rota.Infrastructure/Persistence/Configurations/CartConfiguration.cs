using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class CartConfiguration : IEntityTypeConfiguration<Cart>
{
    public void Configure(EntityTypeBuilder<Cart> builder)
    {
        builder.ToTable("carts");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        // Sepet, istemci kimliğiyle her istekte aranır — kiracı bazında tekil ve indeksli.
        builder.Property(e => e.UniqueIdentifier).HasMaxLength(128).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.UniqueIdentifier }).IsUnique();

        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.DiscountCode).HasMaxLength(64);

        // Satırlar ve olay günlüğü şemasız JSON (Fleetbase deseni).
        builder.Property(e => e.Items).HasColumnType("jsonb");
        builder.Property(e => e.Events).HasColumnType("jsonb");

        builder.HasIndex(e => e.CustomerId);
        builder.HasIndex(e => e.ExpiresAt);
    }
}
