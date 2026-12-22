using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class GoodsReceiptConfiguration : IEntityTypeConfiguration<GoodsReceipt>
{
    public void Configure(EntityTypeBuilder<GoodsReceipt> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.DeliveryNoteNumber).HasMaxLength(64);
        builder.Property(e => e.Notes).HasMaxLength(1024);
        builder.Property(e => e.ReversalReason).HasMaxLength(512);

        // Belge numarası şirket içinde tekil: aynı numarayla iki kabul, üçlü
        // eşleştirmede hangi irsaliyenin karşılığı olduğunu belirsizleştirir.
        builder.HasIndex(e => new { e.CompanyId, e.Number }).IsUnique();

        builder.HasIndex(e => new { e.PurchaseOrderId, e.Status });
    }
}

public sealed class GoodsReceiptLineConfiguration : IEntityTypeConfiguration<GoodsReceiptLine>
{
    public void Configure(EntityTypeBuilder<GoodsReceiptLine> builder)
    {
        builder.Property(e => e.Description).HasMaxLength(256).IsRequired();

        builder.HasIndex(e => e.GoodsReceiptId);
        builder.HasIndex(e => e.PurchaseOrderLineId);
    }
}
