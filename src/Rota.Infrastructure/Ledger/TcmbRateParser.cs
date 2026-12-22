using System.Globalization;
using System.Xml.Linq;

namespace Rota.Infrastructure.Ledger;

/// <summary>TCMB bülteninden okunan tek satır.</summary>
public sealed record TcmbRate(
    string Currency, int Unit, decimal? ForexBuying, decimal? ForexSelling,
    decimal? BanknoteBuying, decimal? BanknoteSelling);

/// <summary>TCMB günlük bülteni.</summary>
public sealed record TcmbBulletin(DateOnly Date, string? BulletinNo, IReadOnlyList<TcmbRate> Rates);

/// <summary>
/// TCMB kur bülteni ayrıştırıcısı — saf, ağ erişimi yok.
///
/// <para>Bülten <c>tcmb.gov.tr/kurlar/today.xml</c> adresinden gelir ve şu biçimdedir:
/// <c>&lt;Tarih_Date Tarih="20.05.2026"&gt;&lt;Currency CurrencyCode="USD"&gt;
/// &lt;Unit&gt;1&lt;/Unit&gt;&lt;ForexBuying&gt;34,1234&lt;/ForexBuying&gt;…</c></para>
/// </summary>
public static class TcmbRateParser
{
    /// <summary>
    /// Bülteni ayrıştırır. Bozuk ya da boş bir kur satırı bültenin tamamını düşürmez —
    /// TCMB kimi para birimi için efektif kur yayımlamaz, alan boş gelir.
    /// </summary>
    public static TcmbBulletin? Parse(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;

        XDocument document;
        try { document = XDocument.Parse(xml); }
        catch (System.Xml.XmlException) { return null; }

        var root = document.Root;
        if (root is null || root.Name.LocalName != "Tarih_Date") return null;

        if (!TryParseDate(root.Attribute("Tarih")?.Value, out var date)) return null;

        var rates = new List<TcmbRate>();

        foreach (var element in root.Elements("Currency"))
        {
            var code = element.Attribute("CurrencyCode")?.Value?.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(code)) continue;

            var unit = int.TryParse(Value(element, "Unit"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var parsedUnit) && parsedUnit > 0
                ? parsedUnit
                : 1;

            var forexBuying = Decimal(element, "ForexBuying");
            var forexSelling = Decimal(element, "ForexSelling");
            var banknoteBuying = Decimal(element, "BanknoteBuying");
            var banknoteSelling = Decimal(element, "BanknoteSelling");

            // Hiçbir kuru olmayan satır (ör. yalnızca çapraz kur verilen para birimi) atlanır.
            if (forexBuying is null && forexSelling is null
                && banknoteBuying is null && banknoteSelling is null) continue;

            rates.Add(new TcmbRate(code, unit, forexBuying, forexSelling, banknoteBuying, banknoteSelling));
        }

        return rates.Count == 0
            ? null
            : new TcmbBulletin(date, root.Attribute("Bulten_No")?.Value?.Trim(), rates);
    }

    /// <summary>Belirli bir günün bülten adresi; <c>null</c> tarih bugünün bültenini verir.</summary>
    public static string BuildUrl(DateOnly? date) => date is { } value
        ? $"https://www.tcmb.gov.tr/kurlar/{value:yyyyMM}/{value:ddMMyyyy}.xml"
        : "https://www.tcmb.gov.tr/kurlar/today.xml";

    private static string? Value(XElement parent, string name) => parent.Element(name)?.Value?.Trim();

    /// <summary>
    /// Bülten ondalık ayracı olarak nokta kullanır; yine de virgüllü biçim gelirse
    /// okunur — tek karakterlik bir biçim değişikliği kur tablosunu boş bırakmasın.
    /// </summary>
    private static decimal? Decimal(XElement parent, string name)
    {
        var raw = Value(parent, name);
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var normalized = raw.Replace(',', '.');

        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
               && value > 0
            ? value
            : null;
    }

    private static bool TryParseDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value?.Trim(), "dd.MM.yyyy", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out date);
}
