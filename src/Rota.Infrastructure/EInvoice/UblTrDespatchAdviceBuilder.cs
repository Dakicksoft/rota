using System.Globalization;
using System.Xml.Linq;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.EInvoice;

/// <summary>
/// UBL-TR 1.2 e-İrsaliye XML üreticisi (GİB <c>DespatchAdvice</c>, <c>TEMELIRSALIYE</c> profili).
///
/// <para>Faturadan üç yapısal farkı var:</para>
/// <list type="bullet">
///   <item>Kök öğe <c>DespatchAdvice</c>, taraflar <c>DespatchSupplierParty</c> /
///         <c>DeliveryCustomerParty</c> (fatura tarafı adlarından farklı).</item>
///   <item><c>IssueTime</c> zorunlu — malın fiilen yola çıktığı saat.</item>
///   <item>Tutar ve vergi bölümü yok; belge malın hareketini belgeler, bedelini değil.
///         Bunun yerine <c>Shipment</c> altında araç plakası ve şoför kimliği taşınır.</item>
/// </list>
/// </summary>
public static class UblTrDespatchAdviceBuilder
{
    private static readonly XNamespace Desp = "urn:oasis:names:specification:ubl:schema:xsd:DespatchAdvice-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static XDocument Build(DespatchAdvice advice, IReadOnlyList<DespatchAdviceLine> lines)
    {
        var ordered = lines.OrderBy(l => l.Sequence).ToList();

        var root = new XElement(Desp + "DespatchAdvice",
            new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc),

            new XElement(Cbc + "UBLVersionID", "2.1"),
            new XElement(Cbc + "CustomizationID", "TR1.2"),
            new XElement(Cbc + "ProfileID", "TEMELIRSALIYE"),
            new XElement(Cbc + "ID", advice.Number),
            new XElement(Cbc + "CopyIndicator", "false"),
            new XElement(Cbc + "UUID", advice.Ettn.ToString()),
            new XElement(Cbc + "IssueDate", Date(advice.DespatchedAt)),
            // Sevk saati GİB tarafından zorunlu tutulur: irsaliye malla birlikte yola çıkar,
            // saat bu hareketin kanıtıdır.
            new XElement(Cbc + "IssueTime", Time(advice.DespatchedAt)),
            new XElement(Cbc + "DespatchAdviceTypeCode", TypeCode(advice.Type)));

        if (!string.IsNullOrWhiteSpace(advice.Notes))
            root.Add(new XElement(Cbc + "Note", advice.Notes));

        root.Add(new XElement(Cbc + "LineCountNumeric", ordered.Count.ToString(CultureInfo.InvariantCulture)));

        root.Add(BuildSupplierParty(advice));
        root.Add(BuildCustomerParty(advice));
        root.Add(BuildShipment(advice));

        foreach (var (line, index) in ordered.Select((l, i) => (l, i + 1)))
            root.Add(BuildLine(line, index));

        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    private static string TypeCode(DespatchAdviceType type) =>
        type == DespatchAdviceType.Matbudan ? "MATBUDAN" : "SEVK";

    private static XElement BuildSupplierParty(DespatchAdvice advice) =>
        new(Cac + "DespatchSupplierParty",
            new XElement(Cac + "Party",
                new XElement(Cac + "PartyIdentification",
                    new XElement(Cbc + "ID", advice.SupplierVkn, new XAttribute("schemeID", "VKN"))),
                new XElement(Cac + "PartyName", new XElement(Cbc + "Name", advice.SupplierTitle)),
                BuildAddress(advice.SupplierAddress, advice.SupplierDistrict, advice.SupplierCity),
                BuildTaxScheme(advice.SupplierTaxOffice)));

    private static XElement BuildCustomerParty(DespatchAdvice advice)
    {
        // Kurumsal alıcı VKN, bireysel alıcı TCKN ile tanımlanır. Entity oluşturulurken
        // ikisinden biri zorunlu tutuluyor, o yüzden burada dal kesin dolu.
        var identifier = !string.IsNullOrWhiteSpace(advice.CustomerVkn)
            ? new XElement(Cbc + "ID", advice.CustomerVkn, new XAttribute("schemeID", "VKN"))
            : new XElement(Cbc + "ID", advice.CustomerTckn, new XAttribute("schemeID", "TCKN"));

        return new XElement(Cac + "DeliveryCustomerParty",
            new XElement(Cac + "Party",
                new XElement(Cac + "PartyIdentification", identifier),
                new XElement(Cac + "PartyName", new XElement(Cbc + "Name", advice.CustomerTitle)),
                BuildAddress(advice.CustomerAddress, advice.CustomerDistrict, advice.CustomerCity),
                BuildTaxScheme(advice.CustomerTaxOffice)));
    }

    /// <summary>
    /// Sevkiyat bloğu: aracın plakası, şoförün kimliği ve varsa taşıyıcı firma.
    /// GİB karayolu sevkiyatında bu bilgiyi belgenin ayrılmaz parçası sayar.
    /// </summary>
    private static XElement BuildShipment(DespatchAdvice advice)
    {
        var stage = new XElement(Cac + "ShipmentStage",
            // 3 = karayolu (UN/ECE Rec 19 taşıma modu kodu).
            new XElement(Cbc + "TransportModeCode", "3"));

        if (!string.IsNullOrWhiteSpace(advice.VehiclePlate))
        {
            stage.Add(new XElement(Cac + "TransportMeans",
                new XElement(Cac + "RoadTransport",
                    new XElement(Cbc + "LicensePlateID", advice.VehiclePlate))));
        }

        if (!string.IsNullOrWhiteSpace(advice.DriverFirstName))
        {
            stage.Add(new XElement(Cac + "DriverPerson",
                new XElement(Cbc + "FirstName", advice.DriverFirstName),
                new XElement(Cbc + "FamilyName", advice.DriverLastName ?? ""),
                string.IsNullOrWhiteSpace(advice.DriverTckn)
                    ? null
                    : new XElement(Cbc + "NationalityID", advice.DriverTckn, new XAttribute("schemeID", "TCKN"))));
        }

        var shipment = new XElement(Cac + "Shipment",
            new XElement(Cbc + "ID", "1"),
            stage);

        // Dorse ayrı bir taşıma aşaması olarak bildirilir — tek ShipmentStage içinde iki
        // LicensePlateID kabul edilmiyor.
        if (!string.IsNullOrWhiteSpace(advice.TrailerPlate))
        {
            shipment.Add(new XElement(Cac + "ShipmentStage",
                new XElement(Cbc + "TransportModeCode", "3"),
                new XElement(Cac + "TransportMeans",
                    new XElement(Cac + "RoadTransport",
                        new XElement(Cbc + "LicensePlateID", advice.TrailerPlate)))));
        }

        if (!string.IsNullOrWhiteSpace(advice.CarrierVkn))
        {
            shipment.Add(new XElement(Cac + "Delivery",
                new XElement(Cac + "CarrierParty",
                    new XElement(Cac + "PartyIdentification",
                        new XElement(Cbc + "ID", advice.CarrierVkn, new XAttribute("schemeID", "VKN"))),
                    new XElement(Cac + "PartyName",
                        new XElement(Cbc + "Name", advice.CarrierTitle ?? advice.CarrierVkn)))));
        }

        return shipment;
    }

    private static XElement BuildLine(DespatchAdviceLine line, int lineNumber)
    {
        var item = new XElement(Cac + "Item",
            new XElement(Cbc + "Name", line.Name));

        if (!string.IsNullOrWhiteSpace(line.Description))
            item.AddFirst(new XElement(Cbc + "Description", line.Description));

        if (!string.IsNullOrWhiteSpace(line.Sku))
            item.Add(new XElement(Cac + "SellersItemIdentification",
                new XElement(Cbc + "ID", line.Sku)));

        return new XElement(Cac + "DespatchLine",
            new XElement(Cbc + "ID", lineNumber.ToString(CultureInfo.InvariantCulture)),
            new XElement(Cbc + "DeliveredQuantity", Quantity(line.Quantity),
                new XAttribute("unitCode", MapUnit(line.Unit))),
            new XElement(Cac + "OrderLineReference",
                new XElement(Cbc + "LineID", lineNumber.ToString(CultureInfo.InvariantCulture))),
            item);
    }

    private static XElement BuildAddress(string? street, string? district, string? city) =>
        new(Cac + "PostalAddress",
            string.IsNullOrWhiteSpace(street) ? null : new XElement(Cbc + "StreetName", street),
            string.IsNullOrWhiteSpace(district) ? null : new XElement(Cbc + "CitySubdivisionName", district),
            string.IsNullOrWhiteSpace(city) ? null : new XElement(Cbc + "CityName", city),
            new XElement(Cac + "Country", new XElement(Cbc + "Name", "Türkiye")));

    private static XElement? BuildTaxScheme(string? taxOffice) =>
        string.IsNullOrWhiteSpace(taxOffice)
            ? null
            : new XElement(Cac + "PartyTaxScheme",
                new XElement(Cac + "TaxScheme", new XElement(Cbc + "Name", taxOffice)));

    private static string Date(DateTime value) =>
        value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Time(DateTime value) =>
        value.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    private static string Quantity(decimal quantity) =>
        quantity.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>Serbest metin birimi UN/ECE Rec 20 koduna eşler; bilinmeyen birim adet (C62) sayılır.</summary>
    private static string MapUnit(string? unit) => unit?.Trim().ToLowerInvariant() switch
    {
        "kg" or "kilogram" => "KGM",
        "ton" or "t" => "TNE",
        "g" or "gram" => "GRM",
        "lt" or "litre" or "l" => "LTR",
        "m" or "metre" => "MTR",
        "m2" or "metrekare" => "MTK",
        "m3" or "metreküp" => "MTQ",
        "km" or "kilometre" => "KMT",
        "paket" or "koli" => "PK",
        "palet" => "PF",
        "kutu" => "BX",
        "çuval" or "cuval" => "BG",
        "düzine" or "duzine" => "DZN",
        "saat" => "HUR",
        "gün" or "gun" => "DAY",
        _ => "C62",   // adet
    };
}
