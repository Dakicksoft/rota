using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class StoredFileConfiguration : IEntityTypeConfiguration<StoredFile>
{
    public void Configure(EntityTypeBuilder<StoredFile> builder)
    {
        builder.ToTable("files");

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();

        builder.Property(e => e.OriginalName).HasMaxLength(512).IsRequired();
        builder.Property(e => e.ContentType).HasMaxLength(191).IsRequired();
        builder.Property(e => e.StorageKey).HasMaxLength(1024).IsRequired();
        builder.Property(e => e.Disk).HasMaxLength(20).IsRequired();
        builder.Property(e => e.Type).HasMaxLength(64).IsRequired();
        builder.Property(e => e.Caption).HasMaxLength(1024);

        builder.HasIndex(e => new { e.CompanyId, e.Type });
        builder.HasIndex(e => e.StorageKey);
    }
}
