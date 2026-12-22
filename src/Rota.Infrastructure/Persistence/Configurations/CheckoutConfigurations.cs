using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class GatewayConfiguration : IEntityTypeConfiguration<Gateway>
{
    public void Configure(EntityTypeBuilder<Gateway> builder)
    {
        builder.ToTable("gateways");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(1024);
        builder.Property(e => e.Code).HasMaxLength(64).IsRequired();
        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.ReturnUrl).HasMaxLength(512);
        builder.Property(e => e.CallbackUrl).HasMaxLength(512);

        // Sağlayıcı sırları — jsonb; API yanıtlarına projeksiyonla asla dâhil edilmez.
        builder.Property(e => e.Config).HasColumnType("jsonb");

        builder.HasIndex(e => new { e.StoreId, e.Code }).IsUnique();
    }
}

public sealed class CheckoutConfiguration : IEntityTypeConfiguration<Checkout>
{
    public void Configure(EntityTypeBuilder<Checkout> builder)
    {
        builder.ToTable("checkouts");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        // Ödeme durumu jetonla sorgulanır; sağlayıcı callback'i de bununla eşleşir.
        builder.Property(e => e.Token).HasMaxLength(80).IsRequired();
        builder.HasIndex(e => e.Token).IsUnique();

        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.PaymentReference).HasMaxLength(128);
        builder.Property(e => e.FailureReason).HasMaxLength(512);

        builder.Property(e => e.CartState).HasColumnType("jsonb");
        builder.Property(e => e.Options).HasColumnType("jsonb");

        builder.HasIndex(e => e.CartId);
        builder.HasIndex(e => e.OrderId);
        builder.HasIndex(e => new { e.StoreId, e.Status });
    }
}
