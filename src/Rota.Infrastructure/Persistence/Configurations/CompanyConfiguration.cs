using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(EntityTypeBuilder<Company> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(64).IsRequired();
        builder.HasIndex(e => e.PublicId).IsUnique();

        builder.Property(e => e.TaxNumber).HasMaxLength(10);

        // Bir şirket = bir kiracı. Tekilliği burada zorlamak şart: uçtaki "bu VKN kayıtlı mı"
        // sorgusu iki eşzamanlı kaydı durduramaz, ikisi de boş sonuç görüp ikisi de yazar.
        //
        // Süzgeç iki koşullu: geçmişte VKN'siz açılmış kayıtlar var (hepsi null, tekil
        // indeks bunları çakıştırırdı) ve pasife alınan bir şirket VKN'sini rehin
        // tutmamalı — şirket kapanıp yeniden kaydolabilir.
        builder.HasIndex(e => e.TaxNumber)
            .IsUnique()
            .HasFilter("tax_number IS NOT NULL AND deleted IS NULL");

        builder.Property(e => e.Slug).HasMaxLength(64).IsRequired();
        builder.HasIndex(e => e.Slug).IsUnique().HasFilter("deleted IS NULL");

        builder.Property(e => e.PortalHost).HasMaxLength(255);
        builder.HasIndex(e => e.PortalHost)
            .IsUnique()
            .HasFilter("portal_host IS NOT NULL AND deleted IS NULL");

        builder.Property(e => e.PortalKey).HasMaxLength(64);

        // Anahtar kiracıyı seçen değer; iki şirkette aynı olamaz. Süzgeç, anahtarı
        // henüz üretilmemiş şirketlerin (hepsi null) birbirini engellememesi için.
        builder.HasIndex(e => e.PortalKey)
            .IsUnique()
            .HasFilter("portal_key IS NOT NULL AND deleted IS NULL");

        builder.Property(e => e.Country).HasMaxLength(2);
        builder.Property(e => e.Currency).HasMaxLength(3);
        builder.Property(e => e.Timezone).HasMaxLength(64);
    }
}
