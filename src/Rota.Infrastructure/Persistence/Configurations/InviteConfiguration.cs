using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class InviteConfiguration : IEntityTypeConfiguration<Invite>
{
    public void Configure(EntityTypeBuilder<Invite> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.Email).HasMaxLength(320).IsRequired();
        builder.Property(e => e.Role).HasMaxLength(50).IsRequired();

        builder.Property(e => e.Code).HasMaxLength(64).IsRequired();
        builder.HasIndex(e => e.Code).IsUnique();

        builder.Property(e => e.Status)
            .HasConversion(
                v => v.ToString(),
                v => (InviteStatus)Enum.Parse(typeof(InviteStatus), v))
            .IsRequired()
            .HasMaxLength(20);
    }
}
