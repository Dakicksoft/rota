using System.Text;

namespace Rota.Infrastructure.Reporting;

/// <summary>
/// Ülke adları ile ISO 3166-1 alpha-2 kodları arasındaki köprü.
///
/// <para><b>Neden gerekli:</b> ülke sütunları veritabanında iki karakter — adres
/// <c>GB</c> tutar, yönetici "İngiltere" yazar. Genişletme olmadan bu süzgeç hiçbir
/// kaydı tutmaz ve boş bir tablo, "hiç sevkiyat olmamış" gibi okunur. Ters yönde de
/// gerekiyor: kırılım <c>GB</c> döndürdüğünde grafik ekseninde "İngiltere" yazmalı.</para>
///
/// <para>Liste tam bir ülke kataloğu değil; Türkiye'nin taşımacılık hacminin yoğunlaştığı
/// ülkeleri kapsar. Tanınmayan kod olduğu gibi gösterilir ve tanınmayan ad olduğu gibi
/// aranır — kapsam dışı kalmak sorguyu bozmaz, yalnız kolaylığı azaltır.</para>
/// </summary>
internal static class CountryAliases
{
    private static readonly string[][] Groups =
    [
        ["Türkiye", "Turkiye", "Turkey", "TR", "TUR"],
        ["İngiltere", "Birleşik Krallık", "United Kingdom", "UK", "GB", "GBR", "England", "Great Britain", "Britain"],
        ["Almanya", "Germany", "DE", "DEU", "Deutschland"],
        ["Fransa", "France", "FR", "FRA"],
        ["İtalya", "Italy", "IT", "ITA", "Italia"],
        ["İspanya", "Spain", "ES", "ESP", "España"],
        ["Hollanda", "Netherlands", "NL", "NLD", "Holland"],
        ["Belçika", "Belgium", "BE", "BEL"],
        ["Avusturya", "Austria", "AT", "AUT"],
        ["İsviçre", "Switzerland", "CH", "CHE"],
        ["Polonya", "Poland", "PL", "POL"],
        ["Romanya", "Romania", "RO", "ROU"],
        ["Bulgaristan", "Bulgaria", "BG", "BGR"],
        ["Yunanistan", "Greece", "GR", "GRC"],
        ["Macaristan", "Hungary", "HU", "HUN"],
        ["Çekya", "Çek Cumhuriyeti", "Czechia", "Czech Republic", "CZ", "CZE"],
        ["Slovakya", "Slovakia", "SK", "SVK"],
        ["Slovenya", "Slovenia", "SI", "SVN"],
        ["Hırvatistan", "Croatia", "HR", "HRV"],
        ["Sırbistan", "Serbia", "RS", "SRB"],
        ["Ukrayna", "Ukraine", "UA", "UKR"],
        ["Rusya", "Russia", "RU", "RUS", "Russian Federation"],
        ["Gürcistan", "Georgia", "GE", "GEO"],
        ["Azerbaycan", "Azerbaijan", "AZ", "AZE"],
        ["İran", "Iran", "IR", "IRN"],
        ["Irak", "Iraq", "IQ", "IRQ"],
        ["Suriye", "Syria", "SY", "SYR"],
        ["İsrail", "Israel", "IL", "ISR"],
        ["Ürdün", "Jordan", "JO", "JOR"],
        ["Lübnan", "Lebanon", "LB", "LBN"],
        ["Suudi Arabistan", "Saudi Arabia", "SA", "SAU"],
        ["Birleşik Arap Emirlikleri", "BAE", "United Arab Emirates", "UAE", "AE", "ARE", "Dubai"],
        ["Katar", "Qatar", "QA", "QAT"],
        ["Kuveyt", "Kuwait", "KW", "KWT"],
        ["Mısır", "Egypt", "EG", "EGY"],
        ["Libya", "Libya", "LY", "LBY"],
        ["Tunus", "Tunisia", "TN", "TUN"],
        ["Cezayir", "Algeria", "DZ", "DZA"],
        ["Fas", "Morocco", "MA", "MAR"],
        ["Kazakistan", "Kazakhstan", "KZ", "KAZ"],
        ["Özbekistan", "Uzbekistan", "UZ", "UZB"],
        ["Türkmenistan", "Turkmenistan", "TM", "TKM"],
        ["İsveç", "Sweden", "SE", "SWE"],
        ["Danimarka", "Denmark", "DK", "DNK"],
        ["Norveç", "Norway", "NO", "NOR"],
        ["Finlandiya", "Finland", "FI", "FIN"],
        ["Portekiz", "Portugal", "PT", "PRT"],
        ["İrlanda", "Ireland", "IE", "IRL"],
        ["Amerika Birleşik Devletleri", "ABD", "Amerika", "United States", "USA", "US", "United States of America"],
        ["Kanada", "Canada", "CA", "CAN"],
        ["Çin", "China", "CN", "CHN"],
        ["Hindistan", "India", "IN", "IND"],
        ["Japonya", "Japan", "JP", "JPN"],
        ["Güney Kore", "South Korea", "KR", "KOR"],
        ["Avustralya", "Australia", "AU", "AUS"],
        ["Brezilya", "Brazil", "BR", "BRA"],
        ["Kuzey Kıbrıs", "KKTC", "Kıbrıs", "Cyprus", "CY", "CYP"],
    ];

    private static readonly Dictionary<string, string[]> Index = Build();
    private static readonly Dictionary<string, string> ByCode = BuildCodes();

    /// <summary>Verilen adı, bilinen eş adlarıyla birlikte döndürür. Tanınmayan ad olduğu gibi döner.</summary>
    public static IEnumerable<string> Expand(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        return Index.TryGetValue(Normalize(value), out var group) ? group : [value.Trim()];
    }

    /// <summary>
    /// ISO kodunu Türkçe adına çevirir; tanınmayan kod olduğu gibi döner.
    ///
    /// <para>Çeviri veritabanında değil bellekte yapılıyor: elli küresel ülkeyi bir
    /// <c>CASE</c> ifadesine açmak her kırılım sorgusunun <c>GROUP BY</c>'ını yüz satırlık
    /// bir ifadeye çevirirdi. Kırılım ham kodla yapılıp etiket sonradan basılıyor.</para>
    /// </summary>
    public static string? Label(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return code;
        return ByCode.TryGetValue(Normalize(code), out var name) ? name : code;
    }

    /// <summary>
    /// İki harfli her üye kodu sayılır, yalnız ilki değil.
    ///
    /// <para>Birleşik Krallık grubunda hem <c>UK</c> hem <c>GB</c> var ve ISO kodu ikincisi.
    /// "İlk iki harfli üyeyi al" kuralı <c>UK</c>'yı seçip <c>GB</c> kayıtlarını
    /// etiketsiz bırakıyordu — grafik ekseninde ülke adı yerine ham kod görünüyordu.</para>
    /// </summary>
    private static Dictionary<string, string> BuildCodes()
    {
        var codes = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var group in Groups)
            foreach (var code in group.Where(name => name.Length == 2))
                codes[Normalize(code)] = group[0];

        return codes;
    }

    private static Dictionary<string, string[]> Build()
    {
        var index = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var group in Groups)
            foreach (var name in group)
                index[Normalize(name)] = group;
        return index;
    }

    /// <summary>
    /// Karşılaştırma anahtarı. Türkçe harfler ASCII karşılıklarına indirgenir: "İngiltere",
    /// "ingiltere" ve "INGILTERE" aynı anahtara düşmeli — <c>OrdinalIgnoreCase</c> noktalı
    /// İ'yi i ile eşleştirmiyor.
    /// </summary>
    private static string Normalize(string value)
    {
        var builder = new StringBuilder(value.Length);

        foreach (var c in value.Trim())
        {
            var mapped = c switch
            {
                'İ' or 'I' or 'ı' or 'i' or 'Î' or 'î' => 'i',
                'Ş' or 'ş' => 's',
                'Ğ' or 'ğ' => 'g',
                'Ü' or 'ü' or 'Û' or 'û' => 'u',
                'Ö' or 'ö' => 'o',
                'Ç' or 'ç' => 'c',
                'Â' or 'â' => 'a',
                'É' or 'é' or 'È' or 'è' => 'e',
                'Ñ' or 'ñ' => 'n',
                _ => char.ToLowerInvariant(c),
            };

            if (mapped is not (' ' or '-' or '.')) builder.Append(mapped);
        }

        return builder.ToString();
    }
}
