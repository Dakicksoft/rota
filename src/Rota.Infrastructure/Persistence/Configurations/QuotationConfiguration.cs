using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class QuotationConfiguration : IEntityTypeConfiguration<Quotation>
{
    public void Configure(EntityTypeBuilder<Quotation> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();
        builder.Property(e => e.CustomerName).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Title).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.LossReason).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.LossNote).HasMaxLength(512);
        builder.Property(e => e.Terms).HasMaxLength(4000);
        builder.Property(e => e.Notes).HasMaxLength(2048);

        // Numara revizyonlar arasında korunur; tekil olan numara+revizyon çiftidir.
        builder.HasIndex(e => new { e.CompanyId, e.Number, e.Revision }).IsUnique();

        builder.HasIndex(e => new { e.CompanyId, e.Status });
        builder.HasIndex(e => e.CustomerId);

        // Gece turu süresi dolan teklifleri bu iki alandan tarıyor.
        builder.HasIndex(e => new { e.Status, e.ValidUntil });
    }
}

public sealed class QuotationLineConfiguration : IEntityTypeConfiguration<QuotationLine>
{
    public void Configure(EntityTypeBuilder<QuotationLine> builder)
    {
        builder.Property(e => e.Description).HasMaxLength(256).IsRequired();
        builder.Property(e => e.OriginCity).HasMaxLength(64);
        builder.Property(e => e.DestinationCity).HasMaxLength(64);
        builder.Property(e => e.Unit).HasMaxLength(16);
        // Defterdeki ledger_invoice_items.tax_rate ile aynı: yüzde, iki ondalık.
        builder.Property(e => e.TaxRate).HasPrecision(5, 2);

        builder.HasIndex(e => e.QuotationId);
    }
}
