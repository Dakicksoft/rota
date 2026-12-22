using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ApiKeyConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Prefix).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Role).HasMaxLength(64).IsRequired();

        builder.Property(e => e.Environment)
            .HasConversion(
                v => v.ToString(),
                v => (ApiKeyEnvironment)Enum.Parse(typeof(ApiKeyEnvironment), v))
            .HasMaxLength(10)
            .IsRequired();

        builder.Property(e => e.KeyHash).IsRequired();

        // Aktif (silinmemiş) anahtarlar için hash benzersiz → hızlı, tekil kimlik-doğrulama araması.
        builder.HasIndex(e => e.KeyHash).IsUnique().HasFilter("(deleted IS NULL)");
    }
}
