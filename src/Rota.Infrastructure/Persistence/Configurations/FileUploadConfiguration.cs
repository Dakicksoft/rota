using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class FileUploadConfiguration : IEntityTypeConfiguration<FileUpload>
{
    public void Configure(EntityTypeBuilder<FileUpload> builder)
    {
        builder.ToTable("file_uploads");

        builder.Property(e => e.StorageKey).HasMaxLength(256).IsRequired();
        builder.Property(e => e.ContentType).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Content).HasColumnType("bytea").IsRequired();

        // Anahtar tek: aynı içerik iki satıra yazılırsa hangisinin indirileceği belirsiz kalır.
        builder.HasIndex(e => e.StorageKey).IsUnique();
    }
}
