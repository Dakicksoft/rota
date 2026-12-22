using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ComplianceDocumentConfiguration : IEntityTypeConfiguration<ComplianceDocument>
{
    public void Configure(EntityTypeBuilder<ComplianceDocument> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.DocumentNumber).HasMaxLength(64);
        builder.Property(e => e.IssuingAuthority).HasMaxLength(128);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        builder.Property(e => e.HolderType).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(32).IsRequired();

        // Sefer başlatmadan önce "bu aracın belgeleri" sorgusu her atamada çalışır.
        builder.HasIndex(e => new { e.CompanyId, e.HolderType, e.HolderId, e.IsArchived });

        // Süresi yaklaşanlar panosu tarih üzerinden tarar.
        builder.HasIndex(e => new { e.CompanyId, e.ExpiresOn });
    }
}
