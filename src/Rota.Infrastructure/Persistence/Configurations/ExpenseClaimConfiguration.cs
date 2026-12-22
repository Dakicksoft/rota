using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ExpenseClaimConfiguration : IEntityTypeConfiguration<ExpenseClaim>
{
    public void Configure(EntityTypeBuilder<ExpenseClaim> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Title).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.RejectionReason).HasMaxLength(512);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.PaymentMethod).HasConversion<string>().HasMaxLength(24).IsRequired();

        builder.HasIndex(e => new { e.CompanyId, e.Number }).IsUnique();

        // Onay kuyruğu: "bekleyen fişler" en sık sorgudur.
        builder.HasIndex(e => new { e.CompanyId, e.Status, e.ClaimDate });
        builder.HasIndex(e => e.CashAdvanceId);
    }
}

public sealed class ExpenseClaimLineConfiguration : IEntityTypeConfiguration<ExpenseClaimLine>
{
    public void Configure(EntityTypeBuilder<ExpenseClaimLine> builder)
    {
        builder.Property(e => e.Description).HasMaxLength(512).IsRequired();
        builder.Property(e => e.DocumentNo).HasMaxLength(64);
        builder.Property(e => e.SupplierName).HasMaxLength(256);
        builder.Property(e => e.SupplierTaxNumber).HasMaxLength(16);

        builder.Property(e => e.Category).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.DocumentKind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.VatRate).HasPrecision(5, 4);

        builder.HasIndex(e => new { e.ClaimId, e.Sequence });
    }
}

public sealed class CashAdvanceConfiguration : IEntityTypeConfiguration<CashAdvance>
{
    public void Configure(EntityTypeBuilder<CashAdvance> builder)
    {
        // Kayıp güncelleme koruması. Aynı avanstan iki eşzamanlı mahsupta kalan tutar kontrolü ikisinde de
        // geçer ve avans limiti aşılır.
        builder.Property(e => e.Version).IsConcurrencyToken();

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();
        builder.Property(e => e.HolderName).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.SourceAccountCode).HasMaxLength(16).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(1024);

        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(24).IsRequired();

        builder.HasIndex(e => new { e.CompanyId, e.Number }).IsUnique();

        // "Sürücünün açık avansı var mı" sorusu sefer öncesi her seferinde sorulur.
        builder.HasIndex(e => new { e.CompanyId, e.DriverId, e.Status });
    }
}
