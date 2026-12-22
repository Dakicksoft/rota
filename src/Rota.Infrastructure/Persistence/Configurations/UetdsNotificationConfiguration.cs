using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class UetdsNotificationConfiguration : IEntityTypeConfiguration<UetdsNotification>
{
    public void Configure(EntityTypeBuilder<UetdsNotification> builder)
    {
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.TakipNo).HasMaxLength(64);
        builder.Property(e => e.Payload).HasColumnType("jsonb");
        builder.Property(e => e.Error).HasMaxLength(1000);
        builder.Property(e => e.ValidationErrors).HasMaxLength(4000);
        builder.Property(e => e.CancelReason).HasMaxLength(512);
        builder.Property(e => e.PlateNumber).HasMaxLength(16);
        builder.Property(e => e.TrailerPlate).HasMaxLength(16);
        builder.Property(e => e.DriverName).HasMaxLength(128);
        builder.Property(e => e.TotalWeightKg).HasPrecision(12, 3);

        // Bir seferin tek bildirimi olur. İkinci satır, aynı seferin bakanlıkta iki kez
        // açılması demektir; bu da denetimde mükerrer bildirim olarak çıkar.
        builder.HasIndex(e => e.ManifestId).IsUnique();

        // Kuyruk turu bu iki alana bakarak tarıyor.
        builder.HasIndex(e => new { e.Status, e.NextAttemptAt });
        builder.HasIndex(e => new { e.CompanyId, e.Status });
    }
}
