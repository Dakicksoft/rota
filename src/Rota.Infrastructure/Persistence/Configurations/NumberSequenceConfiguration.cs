using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class NumberSequenceConfiguration : IEntityTypeConfiguration<NumberSequence>
{
    public void Configure(EntityTypeBuilder<NumberSequence> builder)
    {
        builder.Property(e => e.Kind).HasMaxLength(32).IsRequired();

        // İyimser kilit: iki eşzamanlı artırmadan biri yeniden dener.
        builder.Property(e => e.Version).IsConcurrencyToken();

        // Bir şirketin bir tür/yıl sayacı tektir. İkinci satır, iki ayrı sayacın
        // birbirinden habersiz aynı numarayı üretmesi demek olurdu.
        builder.HasIndex(e => new { e.CompanyId, e.Kind, e.Year }).IsUnique();
    }
}
