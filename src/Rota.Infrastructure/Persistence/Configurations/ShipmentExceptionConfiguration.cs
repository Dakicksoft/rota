using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ShipmentExceptionConfiguration : IEntityTypeConfiguration<ShipmentException>
{
    public void Configure(EntityTypeBuilder<ShipmentException> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.FaultParty).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(2000).IsRequired();
        builder.Property(e => e.EdiReasonCode).HasMaxLength(16);
        builder.Property(e => e.ResolutionNote).HasMaxLength(1000);

        // Açık istisna listesi — tazminat masasının çalışma listesi.
        builder.HasIndex(e => new { e.CompanyId, e.Status, e.OccurredAt });
        // Siparişten istisnaya gitmek ("bu sevkiyatta ne oldu").
        builder.HasIndex(e => e.OrderId);
    }
}
