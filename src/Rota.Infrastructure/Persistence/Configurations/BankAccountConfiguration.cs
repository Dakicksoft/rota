using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class BankAccountConfiguration : IEntityTypeConfiguration<BankAccount>
{
    public void Configure(EntityTypeBuilder<BankAccount> builder)
    {
        // Kayıp güncelleme koruması. Ekstre içe aktarımı bakiyeyi okuyup yazıyor; iki eşzamanlı içe aktarım
        // birbirinin hareketlerini görmez.
        builder.Property(e => e.Version).IsConcurrencyToken();

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
        builder.Property(e => e.BankName).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Branch).HasMaxLength(128);
        builder.Property(e => e.Iban).HasMaxLength(34);
        builder.Property(e => e.AccountNumber).HasMaxLength(40);
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.LedgerAccountCode).HasMaxLength(16).IsRequired();

        // Aynı IBAN iki hesap olarak girilirse ekstre iki yere düşer.
        builder.HasIndex(e => new { e.CompanyId, e.Iban })
            .IsUnique()
            .HasFilter("iban IS NOT NULL AND deleted IS NULL");
    }
}

public sealed class BankTransactionConfiguration : IEntityTypeConfiguration<BankTransaction>
{
    public void Configure(EntityTypeBuilder<BankTransaction> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.BankAccountId).IsRequired();

        builder.Property(e => e.Description).HasMaxLength(512).IsRequired();
        builder.Property(e => e.Reference).HasMaxLength(64);
        builder.Property(e => e.Fingerprint).HasMaxLength(700).IsRequired();
        builder.Property(e => e.MatchStatus).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.MatchedType).HasMaxLength(24);
        builder.Property(e => e.MatchNote).HasMaxLength(512);

        // Aynı ekstre iki kez yüklenirse satırlar çoğalmamalı.
        builder.HasIndex(e => new { e.BankAccountId, e.Fingerprint }).IsUnique();

        // Ekstre ekranı: hesabın hareketleri, yeniden eskiye.
        builder.HasIndex(e => new { e.BankAccountId, e.TransactionDate });
        // Eşleşme bekleyenler.
        builder.HasIndex(e => new { e.CompanyId, e.MatchStatus });
    }
}
