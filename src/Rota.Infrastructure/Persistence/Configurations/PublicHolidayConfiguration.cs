using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class PublicHolidayConfiguration : IEntityTypeConfiguration<PublicHoliday>
{
    public void Configure(EntityTypeBuilder<PublicHoliday> builder)
    {
        builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();

        // Aynı gün iki kez tatil olamaz; olursa izin hesabı o günü iki kez düşer.
        builder.HasIndex(e => new { e.CompanyId, e.Date }).IsUnique();
    }
}
