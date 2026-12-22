namespace Rota.Api.Cors;

/// <summary>
/// CORS'ta izin verilen kaynaklar (origin).
///
/// <para>Sabit liste yapılandırmadan geliyor: konsol, portal ve vitrinin kendi adresleri.
/// Buna ek olarak <b>müşterilerin kendi alan adları</b> veritabanından okunuyor
/// (<c>Store.Host</c> ve <c>Company.PortalHost</c>). Liste yalnızca yapılandırmadan gelseydi,
/// kendi alan adıyla gelen her yeni müşteri için API'yi yeniden dağıtmak gerekirdi.</para>
///
/// <para>Kontrol her istekte ve senkron çalışıyor, veritabanına gidemez. Bu yüzden liste
/// arka planda tazeleniyor ve burada yalnızca bellekteki kümeye bakılıyor. Küme referansı
/// bütün olarak değiştiriliyor: okuyan istek ya eski ya yeni listeyi görüyor, yarı
/// güncellenmiş bir listeyi değil.</para>
/// </summary>
public sealed class TenantOriginProvider
{
    private readonly HashSet<string> _configured;
    private volatile HashSet<string> _tenants = new(StringComparer.OrdinalIgnoreCase);

    public TenantOriginProvider(IEnumerable<string> configuredOrigins)
    {
        _configured = new HashSet<string>(
            configuredOrigins.Select(Normalize).Where(o => o is not null)!,
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Tanılama için: şu an tanınan kiracı kaynak sayısı.</summary>
    public int TenantOriginCount => _tenants.Count;

    public bool IsAllowed(string? origin)
    {
        if (Normalize(origin) is not { } normalized) return false;

        return _configured.Contains(normalized) || _tenants.Contains(normalized);
    }

    /// <summary>
    /// Kiracı alan adlarını yeni listeyle değiştirir. Silinen bir alan adı bir sonraki
    /// tazelemede erişimini kaybediyor — ekleme kadar kaldırmanın da işlemesi gerekiyor.
    /// </summary>
    public void SetTenantHosts(IEnumerable<string> hosts)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var host in hosts)
        {
            if (string.IsNullOrWhiteSpace(host)) continue;

            // Yalnızca https: müşterinin alan adına http üzerinden izin vermek, çerezi ve
            // jetonu şifresiz bir bağlantıya açmak olurdu.
            if (Normalize($"https://{host.Trim()}") is { } origin) set.Add(origin);
        }

        _tenants = set;
    }

    /// <summary>
    /// Kaynağı karşılaştırılabilir biçime getirir: şema + ana bilgisayar + varsayılan
    /// olmayan port. Tarayıcının gönderdiği Origin başlığı sonda eğik çizgi taşımıyor,
    /// veritabanındaki değer ise elle girildiği için taşıyabiliyor.
    /// </summary>
    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        return Uri.TryCreate(value.Trim().TrimEnd('/'), UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Authority)
            : null;
    }
}
