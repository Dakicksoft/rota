using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class WebhookEndpointConfiguration : IEntityTypeConfiguration<WebhookEndpoint>
{
    public void Configure(EntityTypeBuilder<WebhookEndpoint> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Url).HasMaxLength(512).IsRequired();
        builder.Property(e => e.Secret).HasMaxLength(80).IsRequired();
        builder.Property(e => e.Events).HasMaxLength(512).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(256);
        builder.Property(e => e.DisabledReason).HasMaxLength(256);

        // Yayın sırasında yalnızca aktif uçlar taranır.
        builder.HasIndex(e => new { e.CompanyId, e.IsActive });
    }
}

public sealed class WebhookDeliveryConfiguration : IEntityTypeConfiguration<WebhookDelivery>
{
    public void Configure(EntityTypeBuilder<WebhookDelivery> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Event).HasMaxLength(64).IsRequired();
        builder.Property(e => e.Payload).HasColumnType("jsonb").IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.ResponseBody).HasMaxLength(1000);
        builder.Property(e => e.Error).HasMaxLength(512);

        // Yeniden deneme kuyruğu: zamanı gelmiş bekleyen gönderimler.
        builder.HasIndex(e => new { e.Status, e.NextAttemptAt });
        // Uç detay ekranı: son gönderimler.
        builder.HasIndex(e => new { e.EndpointId, e.Created });
    }
}

public sealed class AlertRuleConfiguration : IEntityTypeConfiguration<AlertRule>
{
    public void Configure(EntityTypeBuilder<AlertRule> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Severity).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(128).IsRequired();

        // Tip başına tek kural: ikincisi aynı durumu iki kez uyarır.
        builder.HasIndex(e => new { e.CompanyId, e.Type })
            .IsUnique()
            .HasFilter("deleted IS NULL");
    }
}

public sealed class AlertIncidentConfiguration : IEntityTypeConfiguration<AlertIncident>
{
    public void Configure(EntityTypeBuilder<AlertIncident> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Severity).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.SubjectType).HasMaxLength(32);
        builder.Property(e => e.SubjectLabel).HasMaxLength(128);
        builder.Property(e => e.Message).HasMaxLength(1000).IsRequired();
        builder.Property(e => e.ResolutionNote).HasMaxLength(512);

        // Panel listesi: açık uyarılar, yenisi üstte.
        builder.HasIndex(e => new { e.CompanyId, e.Status, e.TriggeredAt });
        // Bekleme süresi kontrolü: kural + konu.
        builder.HasIndex(e => new { e.RuleId, e.SubjectId, e.TriggeredAt });
    }
}
