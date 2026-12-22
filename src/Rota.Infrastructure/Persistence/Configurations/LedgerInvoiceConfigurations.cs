using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class LedgerInvoiceConfiguration : IEntityTypeConfiguration<LedgerInvoice>
{
    public void Configure(EntityTypeBuilder<LedgerInvoice> builder)
    {
        // Kayıp güncelleme koruması. İki eşzamanlı tahsilatta bakiye kontrolü ikisinde de geçer; fatura fazla tahsil edilir.
        builder.Property(e => e.Version).IsConcurrencyToken();

        builder.ToTable("ledger_invoices");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        // Fatura numarası yasal olarak tekil olmalı (şirket kapsamında).
        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.Number }).IsUnique();

        builder.Property(e => e.CustomerType).HasMaxLength(32);
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.ExchangeRate).HasPrecision(18, 6);
        builder.Property(e => e.RevaluedRate).HasPrecision(18, 6);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(2048);
        builder.Property(e => e.Terms).HasMaxLength(2048);
        builder.Property(e => e.Meta).HasColumnType("jsonb");

        // Tevkifat kodu GİB'in tevkifat türü listesinden gelir; kesir olarak saklanan oran
        // ondalığa çevrilmediği için beyannamede kuruş uyuşmazlığı doğurmaz.
        builder.Property(e => e.WithholdingCode).HasMaxLength(8);
        builder.Property(e => e.DoubtfulReason).HasMaxLength(512);

        // Şüpheli alacak listesi ve karşılık raporu bu alandan tarar.
        builder.HasIndex(e => new { e.CompanyId, e.DoubtfulAt });

        builder.Property(e => e.EInvoiceScenario).HasMaxLength(16);
        builder.Property(e => e.EInvoiceStatus).HasMaxLength(16);
        builder.Property(e => e.EInvoiceError).HasMaxLength(1024);

        builder.HasIndex(e => e.OrderId);
        builder.HasIndex(e => new { e.CustomerType, e.CustomerId });
        // AR yaşlandırma raporu durum + vade üzerinden tarar.
        builder.HasIndex(e => new { e.Status, e.DueDate });
    }
}

public sealed class LedgerInvoiceItemConfiguration : IEntityTypeConfiguration<LedgerInvoiceItem>
{
    public void Configure(EntityTypeBuilder<LedgerInvoiceItem> builder)
    {
        builder.ToTable("ledger_invoice_items");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.Description).HasMaxLength(512).IsRequired();
        builder.Property(e => e.Unit).HasMaxLength(16);

        // Miktar ve KDV oranı ondalıklıdır (0,5 saat hizmet · %10 KDV gibi).
        builder.Property(e => e.Quantity).HasPrecision(18, 4);
        builder.Property(e => e.TaxRate).HasPrecision(5, 2);

        builder.HasIndex(e => e.InvoiceId);
    }
}
