using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Genel amaçlı kategori ağacı (Fleetbase core-api <c>Category</c> karşılığı). Polimorfik <see cref="OwnerType"/>
/// ile farklı sahiplere bağlanır — ürün kategorisi (<c>store</c>), eklenti kategorisi (<c>addon</c>) vb.
/// Kendine referanslı hiyerarşi (<see cref="ParentId"/>) alt kategorileri taşır.
/// </summary>
public sealed class Category : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }
    public string Slug { get; private set; } = null!;

    /// <summary>Kategoriyi kime ait kılar (ör. mağaza id'si) — polimorfik sahip.</summary>
    public Guid? OwnerId { get; private set; }

    /// <summary>Sahip tipi: <c>store</c> (ürün kategorisi), <c>addon</c> (eklenti kategorisi), <c>catalog</c>.</summary>
    public string? OwnerType { get; private set; }

    /// <summary>Üst kategori — kök kategorilerde null.</summary>
    public Guid? ParentId { get; private set; }

    public Guid? IconFileId { get; private set; }
    public int Order { get; private set; }
    public string? Meta { get; private set; }

    private Category() { }

    public static Category Create(
        string name, string? description = null, Guid? ownerId = null, string? ownerType = null,
        Guid? parentId = null, int order = 0, string? slug = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new Category
        {
            PublicId = PublicIdGenerator.New("category"),
            Name = name.Trim(),
            Description = description?.Trim(),
            Slug = Slugify(slug ?? name),
            OwnerId = ownerId,
            OwnerType = ownerType?.Trim().ToLowerInvariant(),
            ParentId = parentId,
            Order = order,
        };
    }

    public void Update(string name, string? description, Guid? parentId, int order)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Description = description?.Trim();
        Slug = Slugify(name);
        ParentId = parentId;
        Order = order;
    }

    public void SetIcon(Guid? fileId) => IconFileId = fileId;

    /// <summary>
    /// URL-güvenli slug üretir. Türkçe karakterleri ASCII karşılıklarına indirger — <c>string.Normalize</c>
    /// ile diyakritik ayrıştırma 'ı'/'ğ' gibi harfleri doğru çözemediğinden eşleme elle yapılır.
    /// </summary>
    internal static string Slugify(string value)
    {
        var lowered = value.Trim().ToLowerInvariant();
        var sb = new System.Text.StringBuilder(lowered.Length);
        var lastWasDash = false;

        foreach (var ch in lowered)
        {
            var mapped = ch switch
            {
                'ı' or 'i' or 'î' => "i",
                'ğ' => "g",
                'ü' or 'û' => "u",
                'ş' => "s",
                'ö' => "o",
                'ç' => "c",
                'â' => "a",
                _ => null,
            };

            if (mapped is not null) { sb.Append(mapped); lastWasDash = false; continue; }

            if (char.IsLetterOrDigit(ch) && ch < 128) { sb.Append(ch); lastWasDash = false; }
            else if (!lastWasDash && sb.Length > 0) { sb.Append('-'); lastWasDash = true; }
        }

        return sb.ToString().Trim('-') is { Length: > 0 } slug ? slug : "kategori";
    }
}
