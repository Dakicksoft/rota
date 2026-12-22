using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Başsız e-ticaret mağazası (Fleetbase Storefront <c>Store</c> karşılığı). <see cref="Key"/> müşteriye
/// dönük <c>/storefront/v1</c> API'sinin taşıyıcı anahtarıdır (mağaza kimliği = anahtar). Sipariş akışı
/// <see cref="OrderConfigId"/> ile Fleet-Ops <see cref="OrderConfig"/>'ine bağlanır — checkout sonunda
/// üretilen sipariş bu akışı kullanır.
/// </summary>
public sealed class Store : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Public API taşıyıcı anahtarı (<c>store_...</c>). Sır değildir — istemci uygulamaya gömülür.</summary>
    public string Key { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }
    public string Slug { get; private set; } = null!;

    /// <summary>
    /// Mağazaya özel vitrin alan adı (ör. <c>magaza.abcticaret.com</c>).
    ///
    /// <para>Vitrin müşterinin kendi markası; tek bir dağıtımdan hizmet verirken hangi
    /// mağaza olduğunu ya bu alan adından ya da <see cref="Slug"/>'dan çözüyoruz. Boşsa
    /// yol parçası ya da yapılandırmadaki anahtar devreye giriyor.</para>
    /// </summary>
    public string? Host { get; private set; }

    /// <summary>
    /// Vitrin alan adını belirler; boş verilirse kaldırılır.
    ///
    /// <para>Değer <b>çıplak ana bilgisayar adı</b> olarak saklanıyor. Vitrin çözümlemede
    /// tarayıcının adres çubuğundaki ana bilgisayarla karşılaştırıyor; şema, port ya da
    /// yol taşıyan bir değer hiçbir zaman eşleşmez ve müşteri "alan adımı tanımladım ama
    /// çalışmıyor" derdi. Bu yüzden <c>https://shop.firma.com/</c> gibi yapıştırılan
    /// adresler de kabul edilip <c>shop.firma.com</c>'a indirgeniyor.</para>
    /// </summary>
    public void SetHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            Host = null;
            return;
        }

        Host = HostName.Normalize(host)
               ?? throw new ArgumentException(
                   "Geçerli bir alan adı girin (ör. magaza.firmaniz.com).", nameof(host));
    }

    public bool Online { get; private set; }
    public string Currency { get; private set; } = "TRY";
    public string TimeZoneId { get; private set; } = "Europe/Istanbul";

    /// <summary>Teslimat kanıtı yöntemi (signature/photo/qr) — siparişlere devredilir.</summary>
    public string? PodMethod { get; private set; }

    /// <summary>Mağaza davranış ayarları (JSON): otomatik kabul/sevk, minimum sepet tutarı, bahşiş vb.</summary>
    public string? Options { get; private set; }

    public string? Meta { get; private set; }
    public string? Socials { get; private set; }

    public Guid? LogoFileId { get; private set; }
    public Guid? BackdropFileId { get; private set; }

    /// <summary>Storefront siparişlerinin kullanacağı Fleet-Ops sipariş akışı.</summary>
    public Guid? OrderConfigId { get; private set; }

    private Store() { }

    public static Store Create(
        string name, string key, string? description = null, string currency = "TRY",
        string timeZoneId = "Europe/Istanbul", string? podMethod = null, Guid? orderConfigId = null,
        bool online = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        return new Store
        {
            PublicId = PublicIdGenerator.New("store"),
            Key = key.Trim(),
            Name = name.Trim(),
            Description = description?.Trim(),
            // Kısa ad benzersizleştirici ekle bitiyor. Vitrin, kiracıyı bilmeden gelen
            // bir istekte mağazayı bu addan çözüyor; dolayısıyla tekillik şirket içinde
            // değil GLOBAL olmak zorunda. Adı yalnızca addan türetmek, iki farklı
            // şirketin "Market" adlı mağazasını çakıştırırdı.
            Slug = $"{Category.Slugify(name)}-{PublicIdGenerator.New("x", 6)[2..]}",
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            TimeZoneId = string.IsNullOrWhiteSpace(timeZoneId) ? "Europe/Istanbul" : timeZoneId.Trim(),
            PodMethod = podMethod?.Trim(),
            OrderConfigId = orderConfigId,
            Online = online,
        };
    }

    public void Update(string name, string? description, string currency, string timeZoneId, string? podMethod)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Description = description?.Trim();
        // Yeniden adlandırmada kısa ad DEĞİŞMİYOR: müşterilere gönderilmiş vitrin
        // bağlantıları o adı taşıyor ve değiştirmek hepsini kırardı.
        if (!string.IsNullOrWhiteSpace(currency)) Currency = currency.Trim().ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(timeZoneId)) TimeZoneId = timeZoneId.Trim();
        PodMethod = podMethod?.Trim();
    }

    /// <summary>
    /// Vitrin adresindeki kısa adı değiştirir.
    ///
    /// <para>Otomatik üretilen ad sonunda rastgele bir ek taşıyor
    /// (<c>abc-market-k7x2mq</c>); müşteriye verilecek adres için sahibin kendi seçtiği
    /// kısa adı yazabilmesi gerekiyor.</para>
    ///
    /// <para><b>Değiştirmek gönderilmiş bağlantıları kırıyor.</b> Eski adres artık hiçbir
    /// mağazaya çözülmüyor; karar sahibin.</para>
    /// </summary>
    public void ChangeSlug(string slug)
    {
        var normalized = NormalizeSlug(slug);

        if (normalized is null)
            throw new ArgumentException(
                "Kısa ad yalnızca küçük harf, rakam ve tire içerebilir; tireyle başlayıp bitemez.",
                nameof(slug));

        if (normalized.Length is < 3 or > 60)
            throw new ArgumentException("Kısa ad 3-60 karakter olmalı.", nameof(slug));

        // Vitrinin kendi sayfa adresleri: bir mağazanın kısa adı bunlardan biri olursa
        // o sayfa artık açılmıyor, adres mağazaya gidiyor.
        if (ReservedSlugs.Contains(normalized))
            throw new ArgumentException($"'{normalized}' ayrılmış bir addır, başka bir ad seçin.", nameof(slug));

        Slug = normalized;
    }

    /// <summary>Vitrinin sayfa yollarıyla çakışamayacak adlar.</summary>
    private static readonly HashSet<string> ReservedSlugs = new(StringComparer.Ordinal)
    {
        "cart", "checkout", "login", "register", "orders", "order-received",
        "account", "api", "admin", "assets", "static",
    };

    /// <summary>Biçimi doğrular ve normalleştirir; uymuyorsa null.</summary>
    private static string? NormalizeSlug(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var trimmed = value.Trim().ToLowerInvariant();

        if (trimmed.StartsWith('-') || trimmed.EndsWith('-') || trimmed.Contains("--", StringComparison.Ordinal))
            return null;

        foreach (var ch in trimmed)
            if (ch is not '-' && !(ch is >= 'a' and <= 'z') && !(ch is >= '0' and <= '9'))
                return null;

        return trimmed;
    }

    public void SetOnline(bool online) => Online = online;
    public void SetOptions(string? optionsJson) => Options = optionsJson;
    public void SetOrderConfig(Guid? orderConfigId) => OrderConfigId = orderConfigId;
    public void SetBranding(Guid? logoFileId, Guid? backdropFileId)
    {
        LogoFileId = logoFileId;
        BackdropFileId = backdropFileId;
    }
}

/// <summary>
/// Mağazanın fiziksel şubesi/deposu. Konum Fleet-Ops <see cref="Place"/>'inden gelir — sipariş
/// oluşurken alım (pickup) adresi olarak kullanılır.
/// </summary>
public sealed class StoreLocation : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid StoreId { get; private set; }
    public Guid PlaceId { get; private set; }
    public string Name { get; private set; } = null!;

    private StoreLocation() { }

    public static StoreLocation Create(Guid storeId, Guid placeId, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new StoreLocation
        {
            PublicId = PublicIdGenerator.New("store_location"),
            StoreId = storeId,
            PlaceId = placeId,
            Name = name.Trim(),
        };
    }

    public void Update(string name, Guid placeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        PlaceId = placeId;
    }
}

/// <summary>
/// Şube çalışma saati (haftanın günü + açılış/kapanış). Aynı gün için birden çok aralık tanımlanabilir
/// (ör. öğle arası). Saatler mağazanın <see cref="Store.TimeZoneId"/>'sine göre yorumlanır.
/// </summary>
public sealed class StoreHour : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid StoreLocationId { get; private set; }

    /// <summary>Haftanın günü — <see cref="System.DayOfWeek"/> ile aynı (0=Pazar).</summary>
    public DayOfWeek DayOfWeek { get; private set; }

    public TimeOnly Start { get; private set; }
    public TimeOnly End { get; private set; }

    private StoreHour() { }

    public static StoreHour Create(Guid storeLocationId, DayOfWeek dayOfWeek, TimeOnly start, TimeOnly end) =>
        new()
        {
            StoreLocationId = storeLocationId,
            DayOfWeek = dayOfWeek,
            Start = start,
            End = end,
        };
}
