using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class AccessorialTariffConfiguration : IEntityTypeConfiguration<AccessorialTariff>
{
    public void Configure(EntityTypeBuilder<AccessorialTariff> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Unit).HasMaxLength(16).IsRequired();
        builder.Property(e => e.FreeUnits).HasPrecision(18, 4);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        // Ücret eklenirken "bu tür için geçerli tarife" aranır; müşteriye özel tarife
        // genel tarifeden önce gelir.
        builder.HasIndex(e => new { e.CompanyId, e.Type, e.CustomerId });
    }
}

public sealed class OrderChargeConfiguration : IEntityTypeConfiguration<OrderCharge>
{
    public void Configure(EntityTypeBuilder<OrderCharge> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Party).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Unit).HasMaxLength(16).IsRequired();
        builder.Property(e => e.Quantity).HasPrecision(18, 4);
        builder.Property(e => e.Notes).HasMaxLength(1024);

        builder.HasIndex(e => e.OrderId);
        builder.HasIndex(e => e.InvoiceId);

        // Otomatik bekleme ücreti durak başına tekildir — yeniden hesaplama mükerrer
        // kalem üretmesin. Elle eklenen kalemler (WaypointId null) bu kısıttan etkilenmez.
        builder.HasIndex(e => new { e.OrderId, e.WaypointId, e.Type })
            .IsUnique()
            .HasFilter("waypoint_id IS NOT NULL AND is_automatic AND deleted IS NULL");
    }
}

public sealed class FuelSurchargeScheduleConfiguration : IEntityTypeConfiguration<FuelSurchargeSchedule>
{
    public void Configure(EntityTypeBuilder<FuelSurchargeSchedule> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Notes).HasMaxLength(1024);

        builder.HasIndex(e => new { e.CompanyId, e.CustomerId, e.IsActive });
    }
}

public sealed class FuelSurchargeBracketConfiguration : IEntityTypeConfiguration<FuelSurchargeBracket>
{
    public void Configure(EntityTypeBuilder<FuelSurchargeBracket> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.Property(e => e.Percent).HasPrecision(6, 2);

        builder.HasIndex(e => new { e.ScheduleId, e.MinPrice });
    }
}
