using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ReconciliationRequestConfiguration : IEntityTypeConfiguration<ReconciliationRequest>
{
    public void Configure(EntityTypeBuilder<ReconciliationRequest> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();
        builder.Property(e => e.PartyType).HasMaxLength(16).IsRequired();
        builder.Property(e => e.PartyName).HasMaxLength(256).IsRequired();
        builder.Property(e => e.PartyTaxNumber).HasMaxLength(16);
        builder.Property(e => e.PartyEmail).HasMaxLength(256);
        builder.Property(e => e.Token).HasMaxLength(64).IsRequired();
        builder.Property(e => e.ResponseNote).HasMaxLength(1024);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(24).IsRequired();

        builder.HasIndex(e => new { e.CompanyId, e.Number }).IsUnique();

        // Jeton kiracıdan bağımsız aranır; genel tekillik şart.
        builder.HasIndex(e => e.Token).IsUnique();

        // Aynı dönem ve cari için ikinci talep açılmasın diye taranır.
        builder.HasIndex(e => new { e.CompanyId, e.Kind, e.Year, e.Month, e.PartyId });
    }
}
