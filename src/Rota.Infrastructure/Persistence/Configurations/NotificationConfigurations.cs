using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Event).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Channel).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();

        builder.Property(e => e.Recipient).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Subject).HasMaxLength(256);
        builder.Property(e => e.Body).HasMaxLength(4000).IsRequired();
        builder.Property(e => e.SourceType).HasMaxLength(32);
        builder.Property(e => e.ProviderMessageId).HasMaxLength(128);
        builder.Property(e => e.Error).HasMaxLength(512);

        // Panelin çan simgesi: kullanıcının okunmamış uygulama içi bildirimleri.
        builder.HasIndex(e => new { e.CompanyId, e.UserId, e.ReadAt });
        // Yeniden deneme kuyruğu.
        builder.HasIndex(e => new { e.Status, e.Attempts });
        // Kaynaktan bildirime gitmek ("bu siparişe ne gönderdik").
        builder.HasIndex(e => new { e.SourceType, e.SourceId });
    }
}

public sealed class NotificationTemplateConfiguration : IEntityTypeConfiguration<NotificationTemplate>
{
    public void Configure(EntityTypeBuilder<NotificationTemplate> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Event).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Channel).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Subject).HasMaxLength(256);
        builder.Property(e => e.Body).HasMaxLength(4000).IsRequired();

        // Olay + kanal başına tek şablon; ikincisi hangisinin geçerli olduğunu belirsizleştirir.
        builder.HasIndex(e => new { e.CompanyId, e.Event, e.Channel })
            .IsUnique()
            .HasFilter("deleted IS NULL");
    }
}

public sealed class NotificationPreferenceConfiguration : IEntityTypeConfiguration<NotificationPreference>
{
    public void Configure(EntityTypeBuilder<NotificationPreference> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.Event).HasConversion<string>().HasMaxLength(32).IsRequired();

        // Olay başına tek tercih kaydı.
        builder.HasIndex(e => new { e.CompanyId, e.Event })
            .IsUnique()
            .HasFilter("deleted IS NULL");
    }
}
