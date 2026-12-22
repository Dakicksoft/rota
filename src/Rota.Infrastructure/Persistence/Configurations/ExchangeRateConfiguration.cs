using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ExchangeRateConfiguration : IEntityTypeConfiguration<ExchangeRate>
{
    public void Configure(EntityTypeBuilder<ExchangeRate> builder)
    {
        builder.Property(r => r.Currency).HasMaxLength(3).IsRequired();
        builder.Property(r => r.Source).HasMaxLength(16).IsRequired();
        builder.Property(r => r.BulletinNo).HasMaxLength(32);

        // Kur dört haneden fazla yayımlanabilir; altı hane yuvarlama kaybını önler.
        builder.Property(r => r.ForexBuying).HasPrecision(18, 6);
        builder.Property(r => r.ForexSelling).HasPrecision(18, 6);
        builder.Property(r => r.BanknoteBuying).HasPrecision(18, 6);
        builder.Property(r => r.BanknoteSelling).HasPrecision(18, 6);

        // Aynı gün aynı para birimi tek satır; yeniden çekim üzerine yazar.
        builder.HasIndex(r => new { r.CompanyId, r.Currency, r.RateDate }).IsUnique();

        // Kur sorgusu daima "şu tarihten geriye en yakın" biçimindedir.
        builder.HasIndex(r => new { r.Currency, r.RateDate });
    }
}
