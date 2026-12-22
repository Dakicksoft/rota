using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class CurrentAccountAdjustmentConfiguration
    : IEntityTypeConfiguration<CurrentAccountAdjustment>
{
    public void Configure(EntityTypeBuilder<CurrentAccountAdjustment> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(512).IsRequired();
        builder.Property(e => e.CounterAccountCode).HasMaxLength(16).IsRequired();
        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();

        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        // Ekstre her açılışta tarafın dekontlarını tarıyor.
        builder.HasIndex(e => new { e.CompanyId, e.PartyId, e.Kind, e.EntryDate });
    }
}
