namespace Rota.Domain.Common;

/// <summary>
/// Türkiye il kodu (plaka) tablosu.
///
/// <para><b>Neden gerekli:</b> U-ETDS ve benzeri resmî servisler ili adıyla değil plaka
/// koduyla ister. Adres kayıtlarında il serbest metin olarak durduğu için ("İstanbul",
/// "ISTANBUL", "istanbul") aradaki çeviri tek yerde ve Türkçe harf katlamasıyla yapılmalı.</para>
/// </summary>
public static class TurkishProvinces
{
    private static readonly (int Code, string Name)[] All =
    [
        (1, "Adana"), (2, "Adıyaman"), (3, "Afyonkarahisar"), (4, "Ağrı"), (5, "Amasya"),
        (6, "Ankara"), (7, "Antalya"), (8, "Artvin"), (9, "Aydın"), (10, "Balıkesir"),
        (11, "Bilecik"), (12, "Bingöl"), (13, "Bitlis"), (14, "Bolu"), (15, "Burdur"),
        (16, "Bursa"), (17, "Çanakkale"), (18, "Çankırı"), (19, "Çorum"), (20, "Denizli"),
        (21, "Diyarbakır"), (22, "Edirne"), (23, "Elazığ"), (24, "Erzincan"), (25, "Erzurum"),
        (26, "Eskişehir"), (27, "Gaziantep"), (28, "Giresun"), (29, "Gümüşhane"), (30, "Hakkâri"),
        (31, "Hatay"), (32, "Isparta"), (33, "Mersin"), (34, "İstanbul"), (35, "İzmir"),
        (36, "Kars"), (37, "Kastamonu"), (38, "Kayseri"), (39, "Kırklareli"), (40, "Kırşehir"),
        (41, "Kocaeli"), (42, "Konya"), (43, "Kütahya"), (44, "Malatya"), (45, "Manisa"),
        (46, "Kahramanmaraş"), (47, "Mardin"), (48, "Muğla"), (49, "Muş"), (50, "Nevşehir"),
        (51, "Niğde"), (52, "Ordu"), (53, "Rize"), (54, "Sakarya"), (55, "Samsun"),
        (56, "Siirt"), (57, "Sinop"), (58, "Sivas"), (59, "Tekirdağ"), (60, "Tokat"),
        (61, "Trabzon"), (62, "Tunceli"), (63, "Şanlıurfa"), (64, "Uşak"), (65, "Van"),
        (66, "Yozgat"), (67, "Zonguldak"), (68, "Aksaray"), (69, "Bayburt"), (70, "Karaman"),
        (71, "Kırıkkale"), (72, "Batman"), (73, "Şırnak"), (74, "Bartın"), (75, "Ardahan"),
        (76, "Iğdır"), (77, "Yalova"), (78, "Karabük"), (79, "Kilis"), (80, "Osmaniye"),
        (81, "Düzce"),
    ];

    private static readonly Dictionary<string, int> ByName = BuildIndex();

    private static readonly Dictionary<int, string> ByCode = All.ToDictionary(p => p.Code, p => p.Name);

    private static Dictionary<string, int> BuildIndex()
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var (code, name) in All)
        {
            index[Normalize(name)] = code;
        }

        // Yaygın eski/alternatif yazımlar. Adres alanı serbest metin olduğu için
        // müşteri kayıtlarında bunlar sıkça geçer.
        index[Normalize("Afyon")] = 3;
        index[Normalize("Icel")] = 33;
        index[Normalize("İçel")] = 33;
        index[Normalize("Maras")] = 46;
        index[Normalize("Urfa")] = 63;
        index[Normalize("Hakkari")] = 30;

        return index;
    }

    /// <summary>İl adından plaka kodu; çözülemezse <c>null</c>.</summary>
    public static int? CodeOf(string? province) =>
        string.IsNullOrWhiteSpace(province) ? null
        : ByName.TryGetValue(Normalize(province), out var code) ? code
        : null;

    /// <summary>Plaka kodundan resmî il adı; tanımsızsa <c>null</c>.</summary>
    public static string? NameOf(int code) => ByCode.GetValueOrDefault(code);

    public static IReadOnlyList<(int Code, string Name)> List => All;

    /// <summary>
    /// Karşılaştırma için ad normalleştirme. Türkçe kültürün <c>ToUpper</c>'ı "i" harfini
    /// "İ" yaptığı için sıralı karşılaştırmada tuzak kurar; katlama burada açıkça yapılır.
    /// </summary>
    private static string Normalize(string value)
    {
        Span<char> buffer = stackalloc char[value.Length];
        var length = 0;

        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch) || ch is '-' or '.' or '\'') continue;

            buffer[length++] = ch switch
            {
                'ı' or 'İ' or 'i' or 'I' => 'i',
                'ş' or 'Ş' => 's',
                'ğ' or 'Ğ' => 'g',
                'ü' or 'Ü' => 'u',
                'ö' or 'Ö' => 'o',
                'ç' or 'Ç' => 'c',
                'â' or 'Â' => 'a',
                'î' or 'Î' => 'i',
                'û' or 'Û' => 'u',
                _ => char.ToLowerInvariant(ch),
            };
        }

        return new string(buffer[..length]);
    }
}
