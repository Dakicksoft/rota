using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ParcelScanConfiguration : IEntityTypeConfiguration<ParcelScan>
{
    public void Configure(EntityTypeBuilder<ParcelScan> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.OrderId).IsRequired();

        builder.Property(e => e.Barcode).HasMaxLength(128).IsRequired();
        builder.Property(e => e.NormalizedBarcode).HasMaxLength(128).IsRequired();
        builder.Property(e => e.ScanType).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Result).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Note).HasMaxLength(512);

        // Mutabakat sorgusu: siparişin belirli aşama + duraktaki okutmaları.
        builder.HasIndex(e => new { e.OrderId, e.ScanType, e.WaypointId });
        // Barkoddan geriye gitmek ("bu etiket nerede okutulmuş").
        builder.HasIndex(e => new { e.CompanyId, e.NormalizedBarcode });
    }
}
