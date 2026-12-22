using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

/// <summary>
/// Storefront mağaza + katalog şeması. Fleet-Ops'a bakan referanslar (Place, OrderConfig, StoredFile)
/// gevşek <see cref="Guid"/> kolonlarıdır — Fleetbase'in modüller-arası gevşek bağ deseni; global sorgu
/// filtresiyle etkileşen FK uyarılarını da önler.
/// </summary>
public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("categories");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(1024);
        builder.Property(e => e.Slug).HasMaxLength(256).IsRequired();
        builder.Property(e => e.OwnerType).HasMaxLength(64);
        builder.Property(e => e.Meta).HasColumnType("jsonb");

        // Sahip + üst kategori sorgularının ikisi de listeleme yollarında sıcak.
        builder.HasIndex(e => new { e.OwnerType, e.OwnerId });
        builder.HasIndex(e => e.ParentId);
    }
}

public sealed class StoreConfiguration : IEntityTypeConfiguration<Store>
{
    public void Configure(EntityTypeBuilder<Store> builder)
    {
        builder.ToTable("stores");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        // Public API anahtarı ile mağaza çözümlemesi kiracıdan bağımsızdır (istek daha kiracıyı
        // bilmeden gelir) — bu yüzden global tekil indeks.
        builder.Property(e => e.Key).HasMaxLength(64).IsRequired();
        builder.HasIndex(e => e.Key).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(2048);
        builder.Property(e => e.Slug).HasMaxLength(256).IsRequired();

        // Vitrin, kiracıyı bilmeden gelen bir istekte mağazayı kısa addan çözüyor —
        // anahtar gibi bu da global tekil olmalı.
        builder.HasIndex(e => e.Slug).IsUnique().HasFilter("deleted IS NULL");

        builder.Property(e => e.Host).HasMaxLength(255);
        builder.HasIndex(e => e.Host).IsUnique().HasFilter("host IS NOT NULL AND deleted IS NULL");

        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.TimeZoneId).HasMaxLength(64).IsRequired();
        builder.Property(e => e.PodMethod).HasMaxLength(32);
        builder.Property(e => e.Options).HasColumnType("jsonb");
        builder.Property(e => e.Meta).HasColumnType("jsonb");
        builder.Property(e => e.Socials).HasColumnType("jsonb");
    }
}

public sealed class StoreLocationConfiguration : IEntityTypeConfiguration<StoreLocation>
{
    public void Configure(EntityTypeBuilder<StoreLocation> builder)
    {
        builder.ToTable("store_locations");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.HasIndex(e => e.StoreId);
    }
}

public sealed class StoreHourConfiguration : IEntityTypeConfiguration<StoreHour>
{
    public void Configure(EntityTypeBuilder<StoreHour> builder)
    {
        builder.ToTable("store_hours");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.HasIndex(e => new { e.StoreLocationId, e.DayOfWeek });
    }
}

public sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(4096);
        builder.Property(e => e.Slug).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Sku).HasMaxLength(64);
        builder.Property(e => e.Barcode).HasMaxLength(64);
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired();
        builder.Property(e => e.WeightUnit).HasMaxLength(16);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Tags).HasColumnType("jsonb");
        builder.Property(e => e.Meta).HasColumnType("jsonb");

        // Vitrin listeleme: mağaza + yayın durumu birlikte filtrelenir.
        builder.HasIndex(e => new { e.StoreId, e.Status });
        builder.HasIndex(e => e.CategoryId);
    }
}

public sealed class ProductVariantConfiguration : IEntityTypeConfiguration<ProductVariant>
{
    public void Configure(EntityTypeBuilder<ProductVariant> builder)
    {
        builder.ToTable("product_variants");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(1024);
        builder.HasIndex(e => e.ProductId);
    }
}

public sealed class ProductVariantOptionConfiguration : IEntityTypeConfiguration<ProductVariantOption>
{
    public void Configure(EntityTypeBuilder<ProductVariantOption> builder)
    {
        builder.ToTable("product_variant_options");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(1024);
        builder.HasIndex(e => e.ProductVariantId);
    }
}

public sealed class ProductAddonConfiguration : IEntityTypeConfiguration<ProductAddon>
{
    public void Configure(EntityTypeBuilder<ProductAddon> builder)
    {
        builder.ToTable("product_addons");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.PublicId).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.CompanyId, e.PublicId }).IsUnique();

        builder.Property(e => e.Name).HasMaxLength(256).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(1024);
        builder.HasIndex(e => e.CategoryId);
    }
}

public sealed class ProductAddonCategoryConfiguration : IEntityTypeConfiguration<ProductAddonCategory>
{
    public void Configure(EntityTypeBuilder<ProductAddonCategory> builder)
    {
        builder.ToTable("product_addon_categories");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(e => e.CompanyId).IsRequired();
        builder.HasIndex(e => e.CompanyId);

        builder.Property(e => e.ExcludedAddons).HasColumnType("jsonb");
        builder.HasIndex(e => new { e.ProductId, e.CategoryId }).IsUnique();
    }
}
