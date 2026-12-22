// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.


using Rota.Domain.Entities;
using Rota.Infrastructure.Persistence.Conversions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

#nullable disable
public class AuditTrailConfiguration : IEntityTypeConfiguration<AuditTrail>
{
    public void Configure(EntityTypeBuilder<AuditTrail> builder)
    {
        builder.HasOne(x => x.Owner)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Navigation(e => e.Owner).AutoInclude();
        builder.Property(t => t.AuditType)
            .HasConversion<string>();
        builder.Property(e => e.AffectedColumns).HasJsonConversion();
        builder.Property(u => u.OldValues).HasJsonConversion();
        builder.Property(u => u.NewValues).HasJsonConversion();
        builder.Property(u => u.PrimaryKey).HasJsonConversion();
        builder.Ignore(x => x.TemporaryProperties);
        builder.Ignore(x => x.HasTemporaryProperties);
        builder.Property(x => x.DebugView).HasMaxLength(int.MaxValue);
        builder.Property(x => x.ErrorMessage).HasMaxLength(int.MaxValue);

        // Denetim ekranının asıl sorgusu: şirketin son değişiklikleri, yeniden eskiye.
        builder.HasIndex(x => new { x.CompanyId, x.DateTime });
        // "Bu kaydı kim değiştirdi" ve "bu kullanıcı ne yaptı" filtreleri.
        builder.HasIndex(x => new { x.CompanyId, x.TableName, x.DateTime });
        builder.HasIndex(x => new { x.CompanyId, x.UserId, x.DateTime });
    }
}
