using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Subject).HasMaxLength(200);
        builder.Property(e => e.LastMessagePreview).HasMaxLength(120);

        // Sürücü başına tek konuşma; ikincisi mesajları ikiye böler.
        builder.HasIndex(e => e.DriverId)
            .IsUnique()
            .HasFilter("deleted IS NULL");

        // Panel listesi: cevap bekleyenler üstte.
        builder.HasIndex(e => new { e.CompanyId, e.IsClosed, e.LastMessageAt });
    }
}

public sealed class ConversationMessageConfiguration : IEntityTypeConfiguration<ConversationMessage>
{
    public void Configure(EntityTypeBuilder<ConversationMessage> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.ConversationId).IsRequired();

        builder.Property(e => e.Author).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Body).HasMaxLength(4000).IsRequired();

        // Sohbet ekranı: konuşmanın son mesajları.
        builder.HasIndex(e => new { e.ConversationId, e.SentAt });
    }
}
