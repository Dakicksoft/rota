using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class NegotiableInstrumentConfiguration : IEntityTypeConfiguration<NegotiableInstrument>
{
    public void Configure(EntityTypeBuilder<NegotiableInstrument> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Direction).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(24).IsRequired();

        builder.Property(e => e.SerialNumber).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.DrawerName).HasMaxLength(256).IsRequired();
        builder.Property(e => e.DrawerTaxNumber).HasMaxLength(16);
        builder.Property(e => e.BankName).HasMaxLength(128);
        builder.Property(e => e.BankBranch).HasMaxLength(128);
        builder.Property(e => e.CollectionBank).HasMaxLength(128);
        builder.Property(e => e.PartyType).HasMaxLength(16);
        builder.Property(e => e.BounceReason).HasMaxLength(512);
        builder.Property(e => e.Notes).HasMaxLength(1000);

        // Portföy ekranının asıl sorgusu: açık evrak, vadeye göre.
        builder.HasIndex(e => new { e.CompanyId, e.Status, e.DueDate });
        // Carinin evrakları ("bu müşteriden elimde ne var").
        builder.HasIndex(e => new { e.CompanyId, e.PartyId });

        // Aynı bankanın aynı çek numarası iki kez girilirse portföy şişer.
        builder.HasIndex(e => new { e.CompanyId, e.Direction, e.SerialNumber })
            .IsUnique()
            .HasFilter("deleted IS NULL");
    }
}
