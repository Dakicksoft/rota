using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ShipmentRequestConfiguration : IEntityTypeConfiguration<ShipmentRequest>
{
    public void Configure(EntityTypeBuilder<ShipmentRequest> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.PublicId).HasMaxLength(64).IsRequired();
        builder.HasIndex(e => e.PublicId).IsUnique().HasFilter("deleted IS NULL");

        builder.Property(e => e.PickupAddress).HasMaxLength(500).IsRequired();
        builder.Property(e => e.DropoffAddress).HasMaxLength(500).IsRequired();
        builder.Property(e => e.PickupContact).HasMaxLength(200);
        builder.Property(e => e.DropoffContact).HasMaxLength(200);
        builder.Property(e => e.CargoDescription).HasMaxLength(500).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(2000);
        builder.Property(e => e.RejectionReason).HasMaxLength(500);

        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);

        // Operasyonun ilk sorusu "bekleyen talep var mı" — liste ekranı bu indeksten
        // besleniyor ve talep sayısı arttıkça tam tarama yapılmasın.
        builder.HasIndex(e => new { e.CompanyId, e.Status });

        // Müşteri kendi taleplerini tarihe göre görüyor.
        builder.HasIndex(e => new { e.CustomerId, e.Created });
    }
}
