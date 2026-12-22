using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class ServiceRateConfiguration : IEntityTypeConfiguration<ServiceRate>
{
    public void Configure(EntityTypeBuilder<ServiceRate> builder)
    {
        builder.ToTable("service_rates");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.ServiceName).HasMaxLength(256).IsRequired();
        builder.Property(e => e.ServiceType).HasMaxLength(64);
        builder.Property(e => e.PerUnitType).HasMaxLength(8);
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.CodCalculationMethod).HasMaxLength(16);
        builder.Property(e => e.PeakHoursCalculationMethod).HasMaxLength(16);

        builder.Property(e => e.RateCalculationMethod)
            .HasConversion(v => v.ToString(), v => (RateCalculationMethod)Enum.Parse(typeof(RateCalculationMethod), v))
            .HasMaxLength(32).IsRequired();

        builder.HasIndex(e => new { e.CompanyId, e.ServiceAreaId });
    }
}

public sealed class ServiceRateFeeConfiguration : IEntityTypeConfiguration<ServiceRateFee>
{
    public void Configure(EntityTypeBuilder<ServiceRateFee> builder)
    {
        builder.ToTable("service_rate_fees");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.Label).HasMaxLength(128);
        builder.HasIndex(e => e.ServiceRateId);
    }
}

public sealed class ServiceRateParcelFeeConfiguration : IEntityTypeConfiguration<ServiceRateParcelFee>
{
    public void Configure(EntityTypeBuilder<ServiceRateParcelFee> builder)
    {
        builder.ToTable("service_rate_parcel_fees");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.Size).HasMaxLength(32);
        builder.Property(e => e.DimensionsUnit).HasMaxLength(16);
        builder.Property(e => e.WeightUnit).HasMaxLength(16);
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.HasIndex(e => e.ServiceRateId);
    }
}

public sealed class ServiceQuoteConfiguration : IEntityTypeConfiguration<ServiceQuote>
{
    public void Configure(EntityTypeBuilder<ServiceQuote> builder)
    {
        builder.ToTable("service_quotes");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.RequestId).HasMaxLength(64).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.Meta).HasColumnType("jsonb");
        builder.HasIndex(e => e.PayloadId);
    }
}

public sealed class ServiceQuoteItemConfiguration : IEntityTypeConfiguration<ServiceQuoteItem>
{
    public void Configure(EntityTypeBuilder<ServiceQuoteItem> builder)
    {
        builder.ToTable("service_quote_items");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.Code).HasMaxLength(32).IsRequired();
        builder.Property(e => e.Details).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.HasIndex(e => e.ServiceQuoteId);
    }
}

public sealed class PurchaseRateConfiguration : IEntityTypeConfiguration<PurchaseRate>
{
    public void Configure(EntityTypeBuilder<PurchaseRate> builder)
    {
        builder.ToTable("purchase_rates");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.CustomerType).HasMaxLength(32);
        builder.Property(e => e.Status).HasMaxLength(32).IsRequired();
        builder.HasIndex(e => e.OrderId);
    }
}
