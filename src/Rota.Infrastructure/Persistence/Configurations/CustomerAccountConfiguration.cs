using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class CustomerAccountConfiguration : IEntityTypeConfiguration<CustomerAccount>
{
    public void Configure(EntityTypeBuilder<CustomerAccount> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.ContactId).IsRequired();
        // Bir kişinin en fazla bir giriş hesabı olur.
        builder.HasIndex(e => e.ContactId).IsUnique();

        builder.Property(e => e.Email).HasMaxLength(256).IsRequired();
        // Giriş kimliği kiracı içinde tekil. Silinmiş hesapların e-postası yeniden
        // kullanılabilsin diye filtreli indeks (soft-delete ile uyumlu).
        builder.HasIndex(e => new { e.CompanyId, e.Email })
            .IsUnique()
            .HasFilter("deleted IS NULL");

        builder.Property(e => e.PasswordHash).HasMaxLength(512).IsRequired();
        builder.Property(e => e.EmailVerificationTokenHash).HasMaxLength(128);
        builder.Property(e => e.PasswordResetTokenHash).HasMaxLength(128);
    }
}

public sealed class CustomerSessionConfiguration : IEntityTypeConfiguration<CustomerSession>
{
    public void Configure(EntityTypeBuilder<CustomerSession> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();

        builder.Property(e => e.TokenHash).HasMaxLength(128).IsRequired();
        // Her istekte jeton özetiyle aranır — tekil indeks hem hızlandırır hem çakışmayı önler.
        builder.HasIndex(e => e.TokenHash).IsUnique();

        builder.HasIndex(e => new { e.CustomerAccountId, e.ExpiresAt });

        builder.Property(e => e.UserAgent).HasMaxLength(400);
        builder.Property(e => e.IpAddress).HasMaxLength(64);
    }
}
