using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class FreightTariffConfiguration : IEntityTypeConfiguration<FreightTariff>
{
    public void Configure(EntityTypeBuilder<FreightTariff> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(512);

        // Teklif anında aday tarifeler: şirketin yürürlükteki listeleri + müşteriye özel olan.
        builder.HasIndex(e => new { e.CompanyId, e.IsActive, e.CustomerId });
    }
}

public sealed class FreightLaneConfiguration : IEntityTypeConfiguration<FreightLane>
{
    public void Configure(EntityTypeBuilder<FreightLane> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.TariffId).IsRequired();

        builder.Property(e => e.OriginCity).HasMaxLength(64).IsRequired();
        builder.Property(e => e.DestinationCity).HasMaxLength(64).IsRequired();
        builder.Property(e => e.Basis).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Mode).HasConversion<string>().HasMaxLength(16);
        builder.Property(e => e.Notes).HasMaxLength(256);

        // Aynı tarifede aynı güzergâh + mod ikinci kez tanımlanırsa hangisinin geçerli
        // olduğu belirsizleşir.
        builder.HasIndex(e => new { e.TariffId, e.OriginCity, e.DestinationCity, e.Mode })
            .IsUnique()
            .HasFilter("deleted IS NULL");
    }
}

public sealed class FreightBracketConfiguration : IEntityTypeConfiguration<FreightBracket>
{
    public void Configure(EntityTypeBuilder<FreightBracket> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.LaneId).IsRequired();

        // Kademeler güzergâh başına yüklenir.
        builder.HasIndex(e => new { e.LaneId, e.MinQuantity });
    }
}
