using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class OrderConfigConfiguration : IEntityTypeConfiguration<OrderConfig>
{
    public void Configure(EntityTypeBuilder<OrderConfig> builder)
    {
        builder.ToTable("order_configs");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Key).HasMaxLength(128).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.Key }).IsUnique();

        builder.Property(e => e.Namespace).HasMaxLength(256);
        builder.Property(e => e.Status).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Flow).HasColumnType("jsonb");
        builder.Property(e => e.Entities).HasColumnType("jsonb");
        builder.Property(e => e.Tags).HasColumnType("jsonb");
        builder.Property(e => e.Meta).HasColumnType("jsonb");
    }
}

public sealed class TrackingNumberConfiguration : IEntityTypeConfiguration<TrackingNumber>
{
    public void Configure(EntityTypeBuilder<TrackingNumber> builder)
    {
        builder.ToTable("tracking_numbers");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.Code).HasMaxLength(32).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.Code }).IsUnique();

        builder.Property(e => e.OwnerType).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Region).HasMaxLength(64);
        builder.Property(e => e.QrCode).HasMaxLength(256);
        builder.Property(e => e.Barcode).HasMaxLength(128);

        builder.HasIndex(e => new { e.OwnerType, e.OwnerId });
    }
}

public sealed class TrackingStatusConfiguration : IEntityTypeConfiguration<TrackingStatus>
{
    public void Configure(EntityTypeBuilder<TrackingStatus> builder)
    {
        builder.ToTable("tracking_statuses");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.Status).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Code).HasMaxLength(64).IsRequired();
        builder.Property(e => e.Details).HasMaxLength(1024);
        builder.Property(e => e.City).HasMaxLength(128);
        builder.Property(e => e.Province).HasMaxLength(128);
        builder.Property(e => e.Meta).HasColumnType("jsonb");
        builder.Property(e => e.Location);

        builder.HasIndex(e => e.TrackingNumberId);
    }
}

public sealed class ProofConfiguration : IEntityTypeConfiguration<Proof>
{
    public void Configure(EntityTypeBuilder<Proof> builder)
    {
        builder.ToTable("proofs");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.SubjectType).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Remarks).HasMaxLength(1024);
        builder.Property(e => e.Data).HasColumnType("jsonb");

        builder.HasIndex(e => e.OrderId);
    }
}
