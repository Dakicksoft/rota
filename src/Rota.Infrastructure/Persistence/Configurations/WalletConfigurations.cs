using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class LedgerWalletConfiguration : IEntityTypeConfiguration<LedgerWallet>
{
    public void Configure(EntityTypeBuilder<LedgerWallet> builder)
    {
        builder.ToTable("ledger_wallets");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.SubjectType).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(1024);
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();

        // Aynı sahip için aynı isimde ikinci cüzdan açılamaz — mükerrer bakiye kaynağını önler.
        builder.HasIndex(e => new { e.CompanyId, e.SubjectType, e.SubjectId, e.Name }).IsUnique();
    }
}

public sealed class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> builder)
    {
        builder.ToTable("transactions");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Direction).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Type).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(1024);
        builder.Property(e => e.Reference).HasMaxLength(128);
        builder.Property(e => e.SourceType).HasMaxLength(32);
        builder.Property(e => e.PaymentMethod).HasMaxLength(32);
        builder.Property(e => e.FailureReason).HasMaxLength(512);
        builder.Property(e => e.Meta).HasColumnType("jsonb");

        // Cüzdan ekstresi ve bakiye mutabakatı bu indeks üzerinden okur.
        builder.HasIndex(e => new { e.WalletId, e.Status, e.Direction });
        builder.HasIndex(e => new { e.SourceType, e.SourceId });
        builder.HasIndex(e => e.ParentTransactionId);
    }
}
