using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Kiracı (tenant) organizasyon — Fleetbase'deki <c>Company</c> karşılığı. Platformdaki tüm
/// operasyonel veri (araç, sürücü, sipariş vb.) bir Company altında izole edilir
/// (bkz. <see cref="ICompanyScoped"/>). Company'nin kendisi tenant kökü olduğu için scoped değildir.
/// </summary>
public sealed class Company : BaseAuditableSoftDeleteEntity
{
    /// <summary>
    /// Şirketin yasal unvanı — fatura, e-İrsaliye ve U-ETDS bildirimlerinde geçen ad.
    /// Kayıt sırasında zorunlu; ekranlarda da bu ad gösteriliyor.
    /// </summary>
    public string Name { get; private set; } = null!;

    /// <summary>
    /// Vergi Kimlik Numarası (10 hane).
    ///
    /// <para>Kiracıyı tanımlayan asıl anahtar: bir şirket = bir kiracı. Aynı VKN ile ikinci
    /// bir kayıt açılamaz, aksi hâlde aynı şirketin iki çalışanı birbirinin verisini
    /// göremeyen iki ayrı hesap açar ve ikisi de eksik bir tabloya bakar.</para>
    ///
    /// <para>Nullable olmasının tek nedeni geçmiş: bu alan gelmeden önce açılmış kayıtlar
    /// var. Yeni kayıtlarda <see cref="Register"/> zorunlu tutuyor.</para>
    /// </summary>
    public string? TaxNumber { get; private set; }

    /// <summary>İnsan-okunur genel kimlik (public_id) — API ve URL'lerde kullanılır.</summary>
    public string PublicId { get; private set; } = null!;

    /// <summary>
    /// URL'de kullanılan kısa ad (ör. <c>abc-lojistik</c>).
    ///
    /// <para>Portal tek bir dağıtımdan bütün kiracılara hizmet verebilsin diye var:
    /// <c>portal.rota.solutions/abc-lojistik</c> adresindeki parça bu. Kiracı başına ayrı
    /// dağıtım ve ayrı yapılandırma, otuz müşteride otuz kurulum demekti.</para>
    ///
    /// <para>Unvandan üretiliyor ve Türkçe harfler çevriliyor — <c>şğüöçı</c> URL'de
    /// yüzde kodlamasına dönüşüp okunmaz bir adres bırakırdı.</para>
    /// </summary>
    public string Slug { get; private set; } = null!;

    /// <summary>
    /// Şirkete özel portal alan adı (ör. <c>musteri.abclojistik.com</c>).
    ///
    /// <para>Kurumsal müşteri kendi markasında bir adres istediğinde kullanılıyor; DNS
    /// o adresi aynı portala yönlendiriyor ve portal kendi ana bilgisayar adından hangi
    /// kiracı olduğunu çözüyor. Boşsa yol parçası ya da yapılandırma anahtarı devreye
    /// giriyor.</para>
    /// </summary>
    public string? PortalHost { get; private set; }

    /// <summary>
    /// Kurumsal müşteri portalının kiracı anahtarı (<c>portal_...</c>).
    ///
    /// <para><b>Neden gerekli:</b> portal giriş ekranı, kullanıcı daha kimliğini
    /// belirtmeden hangi şirkete ait olduğunu bilmek zorunda — müşteri e-postaları
    /// yalnızca şirket içinde tekil, farklı kiracılarda aynı adres serbest. Anahtar
    /// <see cref="Store.Key"/> ile aynı işi görüyor, tek farkı mağazaya değil şirkete
    /// bağlı olması; bir şirketin hiç mağazası olmayabilir.</para>
    ///
    /// <para>Gizli bir sır değil: portalın kendi yapılandırmasında duruyor ve tarayıcıya
    /// iniyor. Yetkiyi veren şey giriş, anahtar yalnızca kiracıyı seçiyor.</para>
    /// </summary>
    public string? PortalKey { get; private set; }

    /// <summary>
    /// Portal anahtarını üretir ya da yeniler. Yenileme mevcut portal oturumlarını
    /// geçersiz kılmaz — oturumlar şirkete bağlı, anahtara değil.
    /// </summary>
    public string RegeneratePortalKey() => PortalKey = "portal_" + PublicIdGenerator.New("k", 24)[2..];

    /// <summary>
    /// Şirkete özel portal alan adını belirler; boş verilirse kaldırılır.
    ///
    /// <para>Mağazanın vitrin alan adıyla aynı kural: değer çıplak ana bilgisayar adı
    /// olarak saklanıyor, çünkü portal çözümlemede tarayıcının adres çubuğundaki
    /// ana bilgisayarla karşılaştırıyor.</para>
    /// </summary>
    public void SetPortalHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            PortalHost = null;
            return;
        }

        PortalHost = HostName.Normalize(host)
                     ?? throw new ArgumentException(
                         "Geçerli bir alan adı girin (ör. portal.firmaniz.com).", nameof(host));
    }

    /// <summary>
    /// Unvandan URL'de kullanılabilir kısa ad üretir.
    ///
    /// <para>Türkçe harfler karşılıklarına çevriliyor: <c>ş→s</c>, <c>ı→i</c>, <c>ğ→g</c>,
    /// <c>ü→u</c>, <c>ö→o</c>, <c>ç→c</c>. Aksi hâlde adres yüzde kodlamasına dönüşür ve
    /// müşteriye gönderilebilir bir bağlantı olmaktan çıkar.</para>
    ///
    /// <para>Sonu benzersizleştirici bir ekle bitiyor: iki şirketin unvanı aynı olabilir
    /// (ör. iki ayrı "Rota Lojistik"), ve kısa ad tekil olmak zorunda.</para>
    /// </summary>
    public static string GenerateSlug(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var builder = new System.Text.StringBuilder(name.Length);

        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            var mapped = ch switch
            {
                'ş' => "s", 'ı' => "i", 'ğ' => "g", 'ü' => "u", 'ö' => "o", 'ç' => "c",
                'â' => "a", 'î' => "i", 'û' => "u",
                _ when char.IsAsciiLetterOrDigit(ch) => ch.ToString(),
                _ => "-",
            };

            builder.Append(mapped);
        }

        // Ardışık ve baştaki/sondaki tireler temizleniyor: "a.ş." gibi ekler üst üste
        // tire bırakıyor ve "abc-lojistik---" gibi bir adres çirkin.
        var slug = string.Join('-', builder.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));

        if (slug.Length > 40) slug = slug[..40].TrimEnd('-');
        if (slug.Length == 0) slug = "sirket";

        return $"{slug}-{PublicIdGenerator.New("x", 6)[2..]}";
    }

    public string Country { get; private set; } = "TR";
    public string Currency { get; private set; } = "TRY";
    public string Timezone { get; private set; } = "Europe/Istanbul";

    private Company() { }

    /// <summary>
    /// Kayıt akışının kullandığı üretici: yasal unvan ve VKN zorunlu.
    ///
    /// <para>VKN burada da doğrulanıyor — uçtaki doğrulama kullanıcıya anlamlı bir hata
    /// vermek için, buradaki ise geçersiz bir numaranın hiçbir yoldan içeri girmemesi için.
    /// Tekillik veritabanındaki kısmi tekil indekste; iki eşzamanlı kayıt yarışını yalnızca
    /// o durdurabilir.</para>
    /// </summary>
    public static Company Register(string legalName, string taxNumber, string? publicId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(legalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(taxNumber);

        var normalized = taxNumber.Trim();

        if (!TurkishIdentifiers.IsValidVkn(normalized))
            throw new ArgumentException("Vergi kimlik numarası geçerli değil.", nameof(taxNumber));

        var company = Create(legalName, publicId);
        company.TaxNumber = normalized;
        return company;
    }

    /// <summary>
    /// VKN'siz üretici — yalnızca demo tohumlaması ve VKN alanından önce açılmış kayıtlar
    /// için. Yeni kayıt akışı <see cref="Register"/> kullanıyor.
    /// </summary>
    public static Company Create(string name, string? publicId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();

        return new Company
        {
            Name = trimmed,
            PublicId = string.IsNullOrWhiteSpace(publicId) ? GeneratePublicId() : publicId!.Trim(),
            Slug = GenerateSlug(trimmed),
        };
    }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    /// <summary>
    /// VKN'yi belirler. Sonradan düzeltme gerekebiliyor: kayıt sırasında yanlış girilen
    /// numara faturaları da bozar, ama değişiklik tekil indekse takılabilir.
    /// </summary>
    public void SetTaxNumber(string taxNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taxNumber);

        var normalized = taxNumber.Trim();

        if (!TurkishIdentifiers.IsValidVkn(normalized))
            throw new ArgumentException("Vergi kimlik numarası geçerli değil.", nameof(taxNumber));

        TaxNumber = normalized;
    }

    /// <summary>
    /// Saat dilimini belirler (IANA kimliği, ör. <c>Europe/Istanbul</c>).
    ///
    /// <para>Bu ayar görsel bir tercih değil: belge ve raporlardaki bütün saatler buna
    /// göre yazılıyor. Yanlış bir kimlik kaydedilirse basılan her belgede saat kayar,
    /// bu yüzden burada doğrulanıyor.</para>
    ///
    /// <para>Doğrulama işletim sisteminin saat dilimi veritabanına bakıyor; tanınmayan
    /// bir kimlik reddediliyor. Kimliğin kendisi değil <b>çözülebilir</b> olması
    /// sorgulanıyor — liste zamanla değişir, sabit bir beyaz liste tutmak yeni
    /// dilimleri sebepsiz reddederdi.</para>
    /// </summary>
    public void SetTimezone(string timezoneId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(timezoneId);

        var normalized = timezoneId.Trim();

        try
        {
            TimeZoneInfo.FindSystemTimeZoneById(normalized);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new ArgumentException($"Saat dilimi tanınmadı: {normalized}", nameof(timezoneId));
        }

        Timezone = normalized;
    }

    /// <summary>
    /// Genel kimlik, projedeki ortak üreticiden.
    ///
    /// <para>Eskiden burada kendi sürümü vardı: <c>Guid.CreateVersion7().ToString("N")[..12]</c>.
    /// Bu, hiç rastgelelik taşımıyordu — v7 GUID'in ilk 48 biti (yani ilk 12 hex hane)
    /// zaman damgasıdır, dolayısıyla aynı milisaniyede üretilen iki kimlik birebir aynı
    /// çıkıyordu. Her kaydın bir kiracı açtığı yeni akışta bu, iki eşzamanlı kaydın
    /// <c>ix_companies_public_id</c> üzerinde çakışması demekti.</para>
    /// </summary>
    private static string GeneratePublicId() => PublicIdGenerator.New("company");
}
