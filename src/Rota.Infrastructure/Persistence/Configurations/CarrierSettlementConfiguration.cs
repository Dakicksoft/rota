using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class CarrierSettlementConfiguration : IEntityTypeConfiguration<CarrierSettlement>
{
    public void Configure(EntityTypeBuilder<CarrierSettlement> builder)
    {
        // Kayıp güncelleme koruması. Ödenen tutar: eşzamanlı iki ödemede hakediş fazla ödenir.
        builder.Property(e => e.Version).IsConcurrencyToken();

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        // Hakediş numarası kiracı içinde tekil — muhasebede mükerrer belge olamaz.
        builder.Property(e => e.Number).HasMaxLength(24).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.Number })
            .IsUnique()
            .HasFilter("deleted IS NULL");

        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.ExchangeRate).HasPrecision(18, 6);
        builder.Property(e => e.RevaluedRate).HasPrecision(18, 6);
        builder.Property(e => e.PaymentReference).HasMaxLength(128);
        builder.Property(e => e.Notes).HasMaxLength(2048);

        // "Bu taşıyıcının açık hakedişleri" ve dönem çakışması sorgusu.
        builder.HasIndex(e => new { e.CompanyId, e.VendorId, e.Status });
        builder.HasIndex(e => new { e.VendorId, e.PeriodStart, e.PeriodEnd });
    }
}

public sealed class CarrierSettlementLineConfiguration : IEntityTypeConfiguration<CarrierSettlementLine>
{
    public void Configure(EntityTypeBuilder<CarrierSettlementLine> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => new { e.SettlementId, e.Sequence });

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(512).IsRequired();
        builder.Property(e => e.Quantity).HasPrecision(18, 4);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        // Bir sefer ya da ücret kalemi yalnızca bir kez hakedişe girer — taslak iki kez
        // üretilirse taşerona iki kez ödeme tahakkuk etmesin.
        builder.HasIndex(e => e.ManifestId);
        builder.HasIndex(e => e.OrderChargeId);
    }
}
