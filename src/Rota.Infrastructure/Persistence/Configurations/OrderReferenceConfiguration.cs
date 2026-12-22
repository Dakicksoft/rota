using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class OrderReferenceConfiguration : IEntityTypeConfiguration<OrderReference>
{
    public void Configure(EntityTypeBuilder<OrderReference> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.OrderId).IsRequired();

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.Value).HasMaxLength(128).IsRequired();
        builder.Property(e => e.NormalizedValue).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Source).HasMaxLength(64);

        // Aramanın asıl indeksi. Benzersiz DEĞİL: parçalı sevkiyatta aynı PO numarası
        // birden çok siparişte görünür.
        builder.HasIndex(e => new { e.CompanyId, e.NormalizedValue });

        // Siparişin referans listesi.
        builder.HasIndex(e => e.OrderId);

        // Aynı siparişe aynı tip + numara ikinci kez eklenmesin.
        builder.HasIndex(e => new { e.OrderId, e.Type, e.NormalizedValue })
            .IsUnique()
            .HasFilter("deleted IS NULL");
    }
}
