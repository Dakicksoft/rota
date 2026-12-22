using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ContactConfiguration : IEntityTypeConfiguration<Contact>
{
    public void Configure(EntityTypeBuilder<Contact> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.WithholdingCode).HasMaxLength(8);
        builder.Property(e => e.Title).HasMaxLength(128);
        builder.Property(e => e.Email).HasMaxLength(256);
        builder.Property(e => e.Phone).HasMaxLength(32);
        builder.Property(e => e.Type).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Status).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(2048);

        // Cari risk
        builder.Property(e => e.BillingStatus).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.CreditHoldReason).HasMaxLength(256);

        // Tahsilat masasının çalışma listesi: limiti olan ya da durumu temiz olmayan cariler.
        builder.HasIndex(e => new { e.CompanyId, e.BillingStatus });

        builder.HasIndex(e => new { e.CompanyId, e.Type });
        builder.HasIndex(e => e.PlaceId);
    }
}
