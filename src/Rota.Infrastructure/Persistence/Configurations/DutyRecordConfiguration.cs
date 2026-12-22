using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class DutyRecordConfiguration : IEntityTypeConfiguration<DutyRecord>
{
    public void Configure(EntityTypeBuilder<DutyRecord> builder)
    {
        builder.Property(e => e.Activity).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Source).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(512);

        // Değerlendirme daima "şu sürücünün son üç haftası" biçiminde sorgular.
        builder.HasIndex(e => new { e.DriverId, e.StartedAt });

        // Açık kayıt araması sık: yeni faaliyet öncekini kapatır.
        builder.HasIndex(e => new { e.CompanyId, e.EndedAt });
    }
}
