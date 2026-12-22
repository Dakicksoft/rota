using Rota.Domain.Entities;
using Rota.Domain.Packing;
using Rota.Infrastructure.Persistence.Conversions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public sealed class LoadPlanConfiguration : IEntityTypeConfiguration<LoadPlan>
{
    public void Configure(EntityTypeBuilder<LoadPlan> builder)
    {
        builder.ToTable("load_plans");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Source).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.BodyType).HasConversion<string>().HasMaxLength(32);
        builder.Property(e => e.Notes).HasMaxLength(2048);
        builder.Property(e => e.UnplacedItems).HasColumnType("jsonb");
        builder.Property(e => e.Pallets).HasJsonConversion().HasColumnType("jsonb");
        builder.Property(e => e.AxleProfile).HasJsonConversion().HasColumnType("jsonb");
        builder.Property(e => e.WorkOrder).HasJsonConversion().HasColumnType("jsonb");

        // Seçenekler eklenmeden önceki planlar o günkü sabit kurallarla üretildi: %90 destek,
        // boşluksuz, katı durak sırası. Varsayılanlar bu yüzden o değerlerdir.
        builder.Property(e => e.MinSupportRatio).HasDefaultValue(PackingOptions.DefaultMinSupportRatio);
        builder.Property(e => e.GapMm).HasDefaultValue(0);
        builder.Property(e => e.LoadingMode).HasConversion<string>().HasMaxLength(16)
            .HasDefaultValue(LoadingMode.Route).HasSentinel(LoadingMode.Route);
        builder.Property(e => e.RouteStrictness).HasConversion<string>().HasMaxLength(16)
            .HasDefaultValue(RouteStrictness.Strict).HasSentinel(RouteStrictness.Strict);
        builder.Property(e => e.SearchDepth).HasConversion<string>().HasMaxLength(16)
            .HasDefaultValue(SearchDepth.Balanced).HasSentinel(SearchDepth.Balanced);
        builder.Ignore(e => e.PackingOptions);

        builder.HasIndex(e => e.VehicleId);
        builder.HasIndex(e => e.SplitGroupId);
        // Sipariş/sefer planı detayında "bu kaydın planı var mı" sorgusu bu indeksten gider.
        builder.HasIndex(e => new { e.Source, e.SourceId });

        // Elle taşımalar plan satırı üzerinden sıralanır: bayat anlık görüntüye göre doğrulanmış
        // ikinci yazma, çakışma hatasıyla reddedilir (bkz. LoadPlan.Version).
        builder.Property(e => e.Version).IsConcurrencyToken();

        // Hesaplanan salt-okunur yardımcılar tabloya yansıtılmaz.
        builder.Ignore(e => e.Bay);
    }
}

public sealed class LoadPlanItemConfiguration : IEntityTypeConfiguration<LoadPlanItem>
{
    public void Configure(EntityTypeBuilder<LoadPlanItem> builder)
    {
        builder.ToTable("load_plan_items");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.Label).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Sku).HasMaxLength(64);

        // Elle taşıma doğrulaması plan verisinden çalışır; kurallar bu yüzden satırda dondurulur.
        builder.Property(e => e.StackingRule).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.AllowedRotations);

        builder.HasIndex(e => new { e.LoadPlanId, e.PackingSequence });
        builder.HasIndex(e => e.ParcelId);

        builder.Property(e => e.LoadedByName).HasMaxLength(128);
        builder.Ignore(e => e.IsLoaded);
        builder.Property(e => e.IsPinned).HasDefaultValue(false);
        builder.Property(e => e.IsOnRamp).HasDefaultValue(false);

        builder.Ignore(e => e.Position);
        builder.Ignore(e => e.Dimensions);
    }
}
