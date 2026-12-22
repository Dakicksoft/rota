using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();
        builder.Property(e => e.VendorName).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.InvoiceNumber).HasMaxLength(64);
        builder.Property(e => e.Notes).HasMaxLength(1024);
        builder.Property(e => e.RejectionReason).HasMaxLength(512);

        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(24).IsRequired();

        builder.HasIndex(e => new { e.CompanyId, e.Number }).IsUnique();

        // Açık siparişler ve onay kuyruğu en sık sorgudur.
        builder.HasIndex(e => new { e.CompanyId, e.Status, e.OrderDate });
        builder.HasIndex(e => e.VendorId);
    }
}

public sealed class PurchaseOrderLineConfiguration : IEntityTypeConfiguration<PurchaseOrderLine>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderLine> builder)
    {
        // Kayıp güncelleme koruması. Teslim alınan miktar: iki eşzamanlı mal kabul sipariş edilenden fazlasını geçirir.
        builder.Property(e => e.Version).IsConcurrencyToken();

        builder.Property(e => e.Description).HasMaxLength(512).IsRequired();
        builder.Property(e => e.TaxRate).HasPrecision(5, 4);

        builder.HasIndex(e => new { e.PurchaseOrderId, e.Sequence });
        builder.HasIndex(e => e.StockItemId);
    }
}
