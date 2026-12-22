using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class DriverConfiguration : IEntityTypeConfiguration<Driver>
{
    public void Configure(EntityTypeBuilder<Driver> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.DriversLicenseNumber).HasMaxLength(64);
        builder.Property(e => e.Phone).HasMaxLength(32);
        builder.Property(e => e.Email).HasMaxLength(256);
        builder.Property(e => e.Status).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Country).HasMaxLength(2);
        builder.Property(e => e.City).HasMaxLength(128);

        // Location: NetTopologySuite Point → PostGIS geometry.
        builder.Property(e => e.Location);

        builder.Property(e => e.Skills).HasColumnType("jsonb");

        // Canlı harita/atama sorguları için (şirket, durum, çevrimiçi).
        // Çevrimiçilik artık LastSeenAt'ten türetiliyor; "uygun ve çevrimiçi sürücü" sorgusu
        // (FindClosestDrivers, panoya sayaç) bu üçlüyü tarıyor.
        builder.HasIndex(e => new { e.CompanyId, e.Status, e.LastSeenAt });
        builder.HasIndex(e => e.VehicleId);

        // Bir giriş hesabı yalnızca tek bir sürücüye bağlanabilir: mobil uçlar sürücüyü
        // "UserId eşleşen ilk kayıt" diye buluyor ve iki eşleşme olduğunda hangisinin
        // geleceği sorgu planına kalırdı. Silinmiş sürücüler dışarıda — kaydı silinen
        // bir sürücünün e-postası yeniden hesap açmayı engellememeli.
        builder.HasIndex(e => e.UserId)
            .IsUnique()
            .HasFilter("user_id IS NOT NULL AND deleted IS NULL");
    }
}
