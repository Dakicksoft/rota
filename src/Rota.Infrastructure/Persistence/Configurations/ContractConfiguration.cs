using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ContractConfiguration : IEntityTypeConfiguration<Contract>
{
    public void Configure(EntityTypeBuilder<Contract> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Number).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Title).HasMaxLength(256).IsRequired();
        builder.Property(e => e.PartyName).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.TerminationReason).HasMaxLength(512);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();

        builder.HasIndex(e => new { e.CompanyId, e.Number }).IsUnique();

        // "Bu cariye hangi fiyat uygulanır" sorgusu her fiyatlamada çalışır.
        builder.HasIndex(e => new { e.CompanyId, e.PartyId, e.Kind, e.Status });

        // Süre takibi bitiş tarihini tarar.
        builder.HasIndex(e => new { e.CompanyId, e.EndsOn });
    }
}

public sealed class ContractTermConfiguration : IEntityTypeConfiguration<ContractTerm>
{
    public void Configure(EntityTypeBuilder<ContractTerm> builder)
    {
        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(512);

        // Aynı sözleşmede aynı şart tek kez bulunur.
        builder.HasIndex(e => new { e.ContractId, e.Type }).IsUnique();
    }
}
