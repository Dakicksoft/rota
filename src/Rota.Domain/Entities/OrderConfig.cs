using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Sipariş yapılandırması (Fleetbase <c>OrderConfig</c>) — sipariş tipi ve <b>yapılandırılabilir durum
/// akışı</b>. <see cref="Flow"/> (JSON) durum makinesini tanımlar; durum sabit enum DEĞİLDİR.
/// <see cref="Entities"/> özel alan tanımlarını taşır. Akışın çalıştırılması Faz 2d'de. Şirkete bağlıdır.
/// </summary>
public sealed class OrderConfig : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string Key { get; private set; } = null!;
    public string? Namespace { get; private set; }
    public string Status { get; private set; } = "active";
    public int Version { get; private set; } = 1;
    public bool CoreService { get; private set; }

    public string? Flow { get; private set; }       // jsonb — durum makinesi
    public string? Entities { get; private set; }    // jsonb — özel alan tanımları
    public string? Tags { get; private set; }        // jsonb
    public string? Meta { get; private set; }

    private OrderConfig() { }

    public static OrderConfig Create(
        string name, string key, string? namespaceValue = null, string? flow = null,
        string? entities = null, string? tags = null, bool coreService = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return new OrderConfig
        {
            PublicId = PublicIdGenerator.New("order_config"),
            Name = name.Trim(),
            Key = key.Trim().ToLowerInvariant(),
            Namespace = namespaceValue?.Trim(),
            Flow = flow,
            Entities = entities,
            Tags = tags,
            CoreService = coreService,
            Status = "active",
            Version = 1,
        };
    }

    public void Update(string name, string? flow, string? entities, string? tags)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Flow = flow;
        Entities = entities;
        Tags = tags;
        Version += 1;
    }
}
