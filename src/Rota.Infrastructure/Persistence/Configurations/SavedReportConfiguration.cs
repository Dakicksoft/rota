using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class SavedReportConfiguration : IEntityTypeConfiguration<SavedReport>
{
    public void Configure(EntityTypeBuilder<SavedReport> builder)
    {
        builder.ToTable("saved_reports");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Title).HasMaxLength(160).IsRequired();
        builder.Property(e => e.Question).HasMaxLength(1024);
        builder.Property(e => e.Dataset).HasMaxLength(64).IsRequired();
        builder.Property(e => e.Chart).HasMaxLength(16).IsRequired();

        // Tarif jsonb: alanlarına göre sorgulanabilsin (ör. "şu kümeyi kullanan raporlar").
        builder.Property(e => e.Spec).HasColumnType("jsonb").IsRequired();

        // Kullanıcının kendi listesi ve panele sabitlenmiş kartlar en sık iki sorgu.
        builder.HasIndex(e => new { e.UserId, e.Created });
        builder.HasIndex(e => new { e.CompanyId, e.IsPinned, e.SortOrder });
    }
}
