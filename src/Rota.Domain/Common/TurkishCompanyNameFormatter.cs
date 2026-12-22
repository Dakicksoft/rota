// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

using System.Globalization;

namespace Rota.Domain.Common;

/// <summary>
/// KAP'tan gelen tamamı büyük harfli şirket adlarını ("AKBANK T.A.Ş.") okunabilir görüntüleme
/// biçimine çevirir ("Akbank T.A.Ş.").
///
/// Basit bir title-case yeterli değildir; Türkçe şirket adlarında korunması gereken üç kalıp var:
/// <list type="bullet">
/// <item>Kurumsal ekler ve noktalı kısaltmalar: <c>A.Ş.</c>, <c>T.A.O.</c>, <c>LTD.</c>, <c>ŞTİ.</c></item>
/// <item>Marka kısaltmaları: <c>QNB</c>, <c>VDF</c>, <c>GYO</c>, <c>TV8</c></item>
/// <item>Küçük kalması gereken bağlaçlar: <c>VE</c> → <c>ve</c></item>
/// </list>
/// Ayrıca Türkçe'ye özgü I/İ dönüşümü için tr-TR kültürü kullanılır ("VARLIK" → "Varlık").
/// </summary>
public static class TurkishCompanyNameFormatter
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Türkçe sesli harfler — kısaltma sezgisi için.</summary>
    private const string Vowels = "AEIİOÖUÜ";

    /// <summary>Her zaman büyük kalan kısaltmalar (noktasız yazımlar dahil).</summary>
    private static readonly HashSet<string> Acronyms = new(StringComparer.OrdinalIgnoreCase)
    {
        "GYO", "GMYO", "MKYO", "YO", "REIT", "AŞ", "TAŞ", "TAO", "AO",
        "LTD", "ŞTİ", "STI", "INC", "LLC", "PLC", "BV", "NV", "AG", "SA",
        "ABD", "TR", "KKTC", "OSB", "AVM", "ARGE"
    };

    /// <summary>Ad ortasında küçük harfle yazılan bağlaçlar.</summary>
    private static readonly HashSet<string> Connectors = new(StringComparer.OrdinalIgnoreCase)
    {
        "VE", "İLE", "ILE"
    };

    /// <summary>
    /// Adı görüntüleme biçimine çevirir. Girdi zaten karışık yazımdaysa (KAP dışı, temiz bir
    /// kaynaktan geliyorsa) dokunulmaz — yalnızca tamamı büyük harf olanlar dönüştürülür.
    /// </summary>
    public static string Format(string? name)
    {
        var input = name?.Trim();
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        // Zaten düzgün yazılmış bir ad ise (en az bir küçük harf içeriyorsa) olduğu gibi bırak.
        if (input != input.ToUpper(Tr))
            return input;

        var tokens = input.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>(tokens.Length);

        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];

            // Bağlaçlar küçük; ancak adın ilk kelimesiyse büyük başlar.
            if (i > 0 && Connectors.Contains(token))
            {
                result.Add(token.ToLower(Tr));
                continue;
            }

            result.Add(FormatToken(token));
        }

        return string.Join(' ', result);
    }

    private static string FormatToken(string token)
    {
        // "A.Ş.", "T.A.O." gibi noktalı kısaltmalar: harfler nokta ile ayrılmışsa büyük bırak.
        if (IsDottedAcronym(token))
            return token.ToUpper(Tr);

        // Nokta/parantez gibi ekleri ayır, çekirdeği değerlendir ("ŞTİ." → "ŞTİ").
        var core = token.Trim('.', ',', '(', ')', '"', '\'');
        if (core.Length == 0)
            return token;

        if (Acronyms.Contains(core))
            return token.ToUpper(Tr);

        // Rakam içeren markalar olduğu gibi kalır: "TV8", "A101".
        if (core.Any(char.IsDigit))
            return token.ToUpper(Tr);

        // Sesli harf içermeyen kısa kelimeler kısaltmadır: "QNB", "VDF", "Z", "D".
        if (core.Length <= 4 && !core.Any(c => Vowels.Contains(char.ToUpper(c, Tr))))
            return token.ToUpper(Tr);

        return TitleCase(token);
    }

    /// <summary>"A.Ş.", "T.A.O." gibi tek harf + nokta tekrarından oluşan kalıp mı?</summary>
    private static bool IsDottedAcronym(string token)
    {
        if (!token.Contains('.')) return false;

        var parts = token.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 && parts.All(p => p.Length == 1 && char.IsLetter(p[0]));
    }

    /// <summary>İlk harf büyük, kalanı küçük (Türkçe I/İ kurallarıyla).</summary>
    private static string TitleCase(string token) =>
        token.Length == 1
            ? token.ToUpper(Tr)
            : char.ToUpper(token[0], Tr) + token[1..].ToLower(Tr);
}
