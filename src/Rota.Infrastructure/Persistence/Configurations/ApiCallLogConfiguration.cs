// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public class ApiCallLogConfiguration : IEntityTypeConfiguration<ApiCallLog>
{
    public void Configure(EntityTypeBuilder<ApiCallLog> builder)
    {
        builder.Property(e => e.Id)
            .HasDefaultValueSql("uuidv7()");
        builder.HasIndex(e => e.UserId);
        builder.HasIndex(e => e.CallTime);
        builder.HasIndex(e => new { e.UserId, e.CallTime });
        builder.Property(e => e.CallTime).HasDefaultValueSql("CURRENT_TIMESTAMP");

        builder.Ignore(e => e.DomainEvents);
    }
}
