using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class DespatchAdviceConfiguration : IEntityTypeConfiguration<DespatchAdvice>
{
    public void Configure(EntityTypeBuilder<DespatchAdvice> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        // İrsaliye numarası kiracı içinde tekil — GİB'e giden belge numarası mükerrer olamaz.
        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.Number })
            .IsUnique()
            .HasFilter("deleted IS NULL");

        builder.Property(e => e.Ettn).IsRequired();
        builder.HasIndex(e => e.Ettn).IsUnique();

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(24).IsRequired();

        builder.HasIndex(e => e.OrderId);
        builder.HasIndex(e => new { e.CompanyId, e.Status });

        builder.Property(e => e.SupplierTitle).HasMaxLength(256).IsRequired();
        builder.Property(e => e.SupplierVkn).HasMaxLength(11).IsRequired();
        builder.Property(e => e.SupplierTaxOffice).HasMaxLength(128);
        builder.Property(e => e.SupplierAddress).HasMaxLength(512);
        builder.Property(e => e.SupplierDistrict).HasMaxLength(128);
        builder.Property(e => e.SupplierCity).HasMaxLength(128);

        builder.Property(e => e.CustomerTitle).HasMaxLength(256).IsRequired();
        builder.Property(e => e.CustomerVkn).HasMaxLength(11);
        builder.Property(e => e.CustomerTckn).HasMaxLength(11);
        builder.Property(e => e.CustomerTaxOffice).HasMaxLength(128);
        builder.Property(e => e.CustomerAddress).HasMaxLength(512);
        builder.Property(e => e.CustomerDistrict).HasMaxLength(128);
        builder.Property(e => e.CustomerCity).HasMaxLength(128);

        builder.Property(e => e.VehiclePlate).HasMaxLength(16);
        builder.Property(e => e.TrailerPlate).HasMaxLength(16);
        builder.Property(e => e.DriverFirstName).HasMaxLength(128);
        builder.Property(e => e.DriverLastName).HasMaxLength(128);
        builder.Property(e => e.DriverTckn).HasMaxLength(11);
        builder.Property(e => e.CarrierVkn).HasMaxLength(11);
        builder.Property(e => e.CarrierTitle).HasMaxLength(256);

        builder.Property(e => e.GibStatus).HasMaxLength(64);
        builder.Property(e => e.GibMessage).HasMaxLength(1024);
        builder.Property(e => e.Notes).HasMaxLength(2048);
    }
}

public sealed class DespatchAdviceLineConfiguration : IEntityTypeConfiguration<DespatchAdviceLine>
{
    public void Configure(EntityTypeBuilder<DespatchAdviceLine> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();

        builder.HasIndex(e => new { e.DespatchAdviceId, e.Sequence });

        builder.Property(e => e.Name).HasMaxLength(512).IsRequired();
        builder.Property(e => e.Sku).HasMaxLength(64);
        builder.Property(e => e.Unit).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Quantity).HasPrecision(18, 4);
        builder.Property(e => e.Description).HasMaxLength(1024);
    }
}
