using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class FeedbackConfiguration : IEntityTypeConfiguration<Feedback>
{
    public void Configure(EntityTypeBuilder<Feedback> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();

        builder.Property(e => e.Subject).HasMaxLength(200).IsRequired();
        builder.Property(e => e.Message).HasMaxLength(4000).IsRequired();
        builder.Property(e => e.PageUrl).HasMaxLength(512);
        builder.Property(e => e.Response).HasMaxLength(4000);

        // Panel varsayılan olarak açık kayıtları listeler.
        builder.HasIndex(e => new { e.CompanyId, e.Status });
    }
}
