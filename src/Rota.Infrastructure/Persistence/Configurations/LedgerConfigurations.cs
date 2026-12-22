using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class LedgerAccountConfiguration : IEntityTypeConfiguration<LedgerAccount>
{
    public void Configure(EntityTypeBuilder<LedgerAccount> builder)
    {
        // Kayıp güncelleme koruması. Önbelleklenmiş bakiye iki eşzamanlı fişte defterden sapar: ikinci kayıt
        // birincinin okuduğu bakiyenin üzerine yazar ve fark sessizce kalır.
        builder.Property(e => e.Version).IsConcurrencyToken();

        builder.ToTable("ledger_accounts");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        // Hesap kodu şirket içinde tekil — otomatik kayıtlar hesabı koddan bulur.
        builder.Property(e => e.Code).HasMaxLength(32).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.Code }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(1024);
        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.Meta).HasColumnType("jsonb");

        builder.HasIndex(e => e.ParentId);
    }
}

public sealed class LedgerJournalConfiguration : IEntityTypeConfiguration<LedgerJournal>
{
    public void Configure(EntityTypeBuilder<LedgerJournal> builder)
    {
        builder.ToTable("ledger_journals");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();

        // Yevmiye numarası şirket içinde tekil. Eskiden hiç indeks yoktu: iki eşzamanlı
        // fiş sessizce aynı numarayı alabiliyordu ve mükerrer yevmiye numarası ancak
        // denetimde ortaya çıkıyordu. Kısıt son savunma hattı; asıl üretim sayaç tablosunda.
        builder.HasIndex(e => new { e.CompanyId, e.Number }).IsUnique();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.ExchangeRate).HasPrecision(18, 6);
        builder.Property(e => e.Description).HasMaxLength(1024);
        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Reference).HasMaxLength(128);
        builder.Property(e => e.SourceType).HasMaxLength(32);
        builder.Property(e => e.Meta).HasColumnType("jsonb");

        // Defter-i kebir ve mizan sorguları hesap + tarih üzerinden gider.
        builder.HasIndex(e => new { e.DebitAccountId, e.EntryDate });
        builder.HasIndex(e => new { e.CreditAccountId, e.EntryDate });
        builder.HasIndex(e => e.EntryDate);

        // Kaynak parmak izi: aynı belge için mükerrer kayıt üretilmesini tespit etmeye yarar.
        builder.HasIndex(e => new { e.SourceType, e.SourceId });
    }
}
