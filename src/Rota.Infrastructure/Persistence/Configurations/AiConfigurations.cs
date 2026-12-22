using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class AiSessionConfiguration : IEntityTypeConfiguration<AiSession>
{
    public void Configure(EntityTypeBuilder<AiSession> builder)
    {
        builder.ToTable("ai_sessions");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Title).HasMaxLength(256).IsRequired();

        // Kullanıcının sohbet listesi son etkinliğe göre sıralanır.
        builder.HasIndex(e => new { e.UserId, e.LastActivityAt });
    }
}

public sealed class AiTaskConfiguration : IEntityTypeConfiguration<AiTask>
{
    public void Configure(EntityTypeBuilder<AiTask> builder)
    {
        builder.ToTable("ai_tasks");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Prompt).HasMaxLength(8192).IsRequired();
        builder.Property(e => e.Answer).HasMaxLength(32768);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.ProposedAction).HasMaxLength(64);
        builder.Property(e => e.ActionSummary).HasMaxLength(1024);
        builder.Property(e => e.Model).HasMaxLength(64);
        builder.Property(e => e.ErrorMessage).HasMaxLength(2048);

        builder.Property(e => e.ProposedArguments).HasColumnType("jsonb");
        builder.Property(e => e.ActionResult).HasColumnType("jsonb");

        builder.HasIndex(e => new { e.SessionId, e.Created });
        // Onay bekleyen görevlerin listelenmesi sık bir sorgu.
        builder.HasIndex(e => new { e.CompanyId, e.Status });
    }
}

public sealed class AiTaskStepConfiguration : IEntityTypeConfiguration<AiTaskStep>
{
    public void Configure(EntityTypeBuilder<AiTaskStep> builder)
    {
        builder.ToTable("ai_task_steps");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Message).HasMaxLength(2048);

        builder.Property(e => e.Input).HasColumnType("jsonb");
        builder.Property(e => e.Output).HasColumnType("jsonb");

        builder.HasIndex(e => new { e.TaskId, e.Sequence });
    }
}
