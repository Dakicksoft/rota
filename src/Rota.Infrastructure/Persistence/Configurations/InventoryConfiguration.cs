using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class WarehouseConfiguration : IEntityTypeConfiguration<Warehouse>
{
    public void Configure(EntityTypeBuilder<Warehouse> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Code).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(1024);

        builder.HasIndex(e => new { e.CompanyId, e.Code }).IsUnique();
        builder.HasIndex(e => e.ParentId);
    }
}

public sealed class StockItemConfiguration : IEntityTypeConfiguration<StockItem>
{
    public void Configure(EntityTypeBuilder<StockItem> builder)
    {
        // Kayıp güncelleme koruması. Miktar ve ağırlıklı ortalama maliyet birlikte yürür; eşzamanlı iki hareket
        // ortalamayı bozar ve maliyet aylarca yanlış hesaplanır.
        builder.Property(e => e.Version).IsConcurrencyToken();

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Code).HasMaxLength(48).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Unit).HasMaxLength(16).IsRequired();
        builder.Property(e => e.Barcode).HasMaxLength(64);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        builder.Property(e => e.Category).HasConversion<string>().HasMaxLength(24).IsRequired();

        builder.HasIndex(e => new { e.CompanyId, e.Code }).IsUnique();
        builder.HasIndex(e => e.Barcode);
    }
}

public sealed class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> builder)
    {
        // Kayıp güncelleme koruması. Depo bakiyesi: eşzamanlı çıkışta ikisi de yeterli stok görür ve depo eksiye düşer.
        builder.Property(e => e.Version).IsConcurrencyToken();

        // Bir kalemin bir depodaki bakiyesi tektir.
        builder.HasIndex(e => new { e.StockItemId, e.WarehouseId }).IsUnique();
        builder.HasIndex(e => e.WarehouseId);
    }
}

public sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.SourceType).HasMaxLength(32);
        builder.Property(e => e.Reference).HasMaxLength(128);
        builder.Property(e => e.Notes).HasMaxLength(512);

        // Hareket geçmişi daima "şu kalemin şu tarih aralığı" biçiminde sorgulanır.
        builder.HasIndex(e => new { e.StockItemId, e.MovementDate });
        builder.HasIndex(e => new { e.CompanyId, e.WarehouseId, e.MovementDate });
    }
}
