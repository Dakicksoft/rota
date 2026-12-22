using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class CurrentAccountOpeningConfiguration : IEntityTypeConfiguration<CurrentAccountOpening>
{
    public void Configure(EntityTypeBuilder<CurrentAccountOpening> builder)
    {
        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(512);

        // Taraf başına tek devir: ikinci bir kayıt açılış bakiyesini sessizce ikiye
        // katlardı. Yeniden girilen devir üzerine yazılıyor.
        builder.HasIndex(e => new { e.CompanyId, e.PartyId, e.Kind }).IsUnique();
    }
}
