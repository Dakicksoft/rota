using System.Globalization;
using System.Xml.Linq;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.EInvoice;

/// <summary>
/// UBL-TR 1.2 fatura XML üreticisi (GİB e-Fatura / e-Arşiv). Şema OASIS UBL 2.1'in Türkiye
/// özelleştirmesidir: <c>UBL-TR 1.2</c> özelleştirme kimliği, <c>TICARIFATURA</c>/<c>EARSIVFATURA</c>
/// senaryo profili, VKN/TCKN taraf kimlikleri ve KDV vergi toplamları.
///
/// <para><b>Tutar birimi:</b> sistemde para kuruş (long) tutulur; UBL ondalıklı ister — dönüşüm
/// burada tek yerde yapılır (<see cref="Money"/>).</para>
/// </summary>
public static class UblTrInvoiceBuilder
{
    private static readonly XNamespace Inv = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    /// <summary>KDV için GİB vergi kodu (0015 = Katma Değer Vergisi).</summary>
    private const string VatTaxCode = "0015";

    public static XDocument Build(
        LedgerInvoice invoice,
        IReadOnlyList<LedgerInvoiceItem> items,
        EInvoiceSupplier supplier,
        EInvoiceCustomer customer,
        EInvoiceScenario scenario,
        Guid ettn)
    {
        var currency = invoice.Currency;
        var profile = scenario == EInvoiceScenario.EFatura ? "TICARIFATURA" : "EARSIVFATURA";

        var root = new XElement(Inv + "Invoice",
            new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc),

            new XElement(Cbc + "UBLVersionID", "2.1"),
            new XElement(Cbc + "CustomizationID", "TR1.2"),
            new XElement(Cbc + "ProfileID", profile),
            new XElement(Cbc + "ID", invoice.Number),
            new XElement(Cbc + "CopyIndicator", "false"),
            // ETTN — faturanın evrensel tekil kimliği; GİB bu değerle mükerrer gönderimi engeller.
            new XElement(Cbc + "UUID", ettn.ToString()),
            new XElement(Cbc + "IssueDate", invoice.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XElement(Cbc + "InvoiceTypeCode", "SATIS"),
            new XElement(Cbc + "DocumentCurrencyCode", currency),
            new XElement(Cbc + "LineCountNumeric", items.Count.ToString(CultureInfo.InvariantCulture)));

        if (!string.IsNullOrWhiteSpace(invoice.Notes))
            root.Add(new XElement(Cbc + "Note", invoice.Notes));

        root.Add(BuildSupplierParty(supplier));
        root.Add(BuildCustomerParty(customer));

        if (invoice.DueDate is { } due)
            root.Add(new XElement(Cac + "PaymentMeans",
                new XElement(Cbc + "PaymentMeansCode", "1"),
                new XElement(Cbc + "PaymentDueDate", due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));

        if (invoice.TaxTotal > 0)
            root.Add(BuildTaxTotal(items, currency, invoice));

        // Tevkifat GİB'de ayrı bir toplam olarak bildirilir: TaxTotal tahsil edilecek KDV'yi,
        // WithholdingTaxTotal tevkif edileni gösterir. İkisinin toplamı hesaplanan KDV'dir.
        if (invoice.WithheldVat > 0)
            root.Add(BuildWithholdingTaxTotal(invoice, currency));

        root.Add(new XElement(Cac + "LegalMonetaryTotal",
            new XElement(Cbc + "LineExtensionAmount", Money(invoice.Subtotal), CurrencyAttr(currency)),
            new XElement(Cbc + "TaxExclusiveAmount", Money(invoice.Subtotal), CurrencyAttr(currency)),
            new XElement(Cbc + "TaxInclusiveAmount", Money(invoice.Total), CurrencyAttr(currency)),
            new XElement(Cbc + "AllowanceTotalAmount", Money(items.Sum(i => i.Discount)), CurrencyAttr(currency)),
            new XElement(Cbc + "PayableAmount", Money(invoice.Total), CurrencyAttr(currency))));

        foreach (var line in items.OrderBy(i => i.Sequence).Select((item, index) => BuildLine(item, index + 1, currency)))
            root.Add(line);

        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    private static XElement BuildSupplierParty(EInvoiceSupplier supplier) =>
        new(Cac + "AccountingSupplierParty",
            new XElement(Cac + "Party",
                new XElement(Cac + "PartyIdentification",
                    new XElement(Cbc + "ID", supplier.Vkn, new XAttribute("schemeID", "VKN"))),
                new XElement(Cac + "PartyName", new XElement(Cbc + "Name", supplier.Title)),
                BuildAddress(supplier.Street, supplier.District, supplier.City, supplier.PostalCode, supplier.Country),
                string.IsNullOrWhiteSpace(supplier.TaxOffice)
                    ? null
                    : new XElement(Cac + "PartyTaxScheme",
                        new XElement(Cac + "TaxScheme", new XElement(Cbc + "Name", supplier.TaxOffice))),
                BuildContact(supplier.Phone, supplier.Email)));

    private static XElement BuildCustomerParty(EInvoiceCustomer customer)
    {
        // Kurumsal alıcı VKN, bireysel alıcı TCKN ile tanımlanır; ikisi de yoksa GİB faturayı reddeder.
        var identifier = !string.IsNullOrWhiteSpace(customer.Vkn)
            ? new XElement(Cbc + "ID", customer.Vkn, new XAttribute("schemeID", "VKN"))
            : !string.IsNullOrWhiteSpace(customer.Tckn)
                ? new XElement(Cbc + "ID", customer.Tckn, new XAttribute("schemeID", "TCKN"))
                : null;

        return new XElement(Cac + "AccountingCustomerParty",
            new XElement(Cac + "Party",
                identifier is null ? null : new XElement(Cac + "PartyIdentification", identifier),
                new XElement(Cac + "PartyName", new XElement(Cbc + "Name", customer.Title)),
                BuildAddress(customer.Street, customer.District, customer.City, customer.PostalCode, customer.Country),
                string.IsNullOrWhiteSpace(customer.TaxOffice)
                    ? null
                    : new XElement(Cac + "PartyTaxScheme",
                        new XElement(Cac + "TaxScheme", new XElement(Cbc + "Name", customer.TaxOffice))),
                BuildContact(null, customer.Email)));
    }

    private static XElement BuildAddress(
        string? street, string? district, string? city, string? postalCode, string country) =>
        new(Cac + "PostalAddress",
            string.IsNullOrWhiteSpace(street) ? null : new XElement(Cbc + "StreetName", street),
            string.IsNullOrWhiteSpace(district) ? null : new XElement(Cbc + "CitySubdivisionName", district),
            string.IsNullOrWhiteSpace(city) ? null : new XElement(Cbc + "CityName", city),
            string.IsNullOrWhiteSpace(postalCode) ? null : new XElement(Cbc + "PostalZone", postalCode),
            new XElement(Cac + "Country", new XElement(Cbc + "Name", country)));

    private static XElement? BuildContact(string? phone, string? email) =>
        string.IsNullOrWhiteSpace(phone) && string.IsNullOrWhiteSpace(email)
            ? null
            : new XElement(Cac + "Contact",
                string.IsNullOrWhiteSpace(phone) ? null : new XElement(Cbc + "Telephone", phone),
                string.IsNullOrWhiteSpace(email) ? null : new XElement(Cbc + "ElectronicMail", email));

    /// <summary>
    /// KDV toplamı — oran bazında alt toplamlara ayrılır. Aynı faturada farklı oranlar
    /// bulunabildiğinden (TR'de yaygın) her oran ayrı bir <c>TaxSubtotal</c> olur.
    /// </summary>
    private static XElement BuildTaxTotal(
        IReadOnlyList<LedgerInvoiceItem> items, string currency, LedgerInvoice invoice)
    {
        // Tevkifatlı faturada TaxTotal tahsil edilecek KDV'yi taşır; tevkif edilen kısım
        // ayrı bir WithholdingTaxTotal olarak bildirilir. Buraya hesaplanan KDV'nin
        // tamamını yazmak, GİB tarafında ödenecek KDV'nin iki kez sayılması demektir.
        var element = new XElement(Cac + "TaxTotal",
            new XElement(Cbc + "TaxAmount", Money(invoice.CollectedVat), CurrencyAttr(currency)));

        var ratio = invoice.TaxTotal > 0
            ? (decimal)invoice.CollectedVat / invoice.TaxTotal
            : 1m;

        foreach (var group in items.Where(i => i.TaxAmount > 0).GroupBy(i => i.TaxRate).OrderBy(g => g.Key))
        {
            var groupTax = group.Sum(i => i.TaxAmount);

            element.Add(new XElement(Cac + "TaxSubtotal",
                new XElement(Cbc + "TaxableAmount", Money(group.Sum(i => i.LineTotal)), CurrencyAttr(currency)),
                new XElement(Cbc + "TaxAmount",
                    Money((long)Math.Round(groupTax * ratio, MidpointRounding.AwayFromZero)),
                    CurrencyAttr(currency)),
                new XElement(Cbc + "Percent", Rate(group.Key)),
                new XElement(Cac + "TaxCategory",
                    new XElement(Cac + "TaxScheme",
                        new XElement(Cbc + "Name", "KDV"),
                        new XElement(Cbc + "TaxTypeCode", VatTaxCode)))));
        }

        return element;
    }

    /// <summary>
    /// Tevkifat toplamı. Oran GİB'de yüzde olarak bildirilir (2/10 → 20), tevkifat kodu
    /// da <c>TaxTypeCode</c> alanına yazılır.
    /// </summary>
    private static XElement BuildWithholdingTaxTotal(LedgerInvoice invoice, string currency) =>
        new(Cac + "WithholdingTaxTotal",
            new XElement(Cbc + "TaxAmount", Money(invoice.WithheldVat), CurrencyAttr(currency)),
            new XElement(Cac + "TaxSubtotal",
                new XElement(Cbc + "TaxableAmount", Money(invoice.TaxTotal), CurrencyAttr(currency)),
                new XElement(Cbc + "TaxAmount", Money(invoice.WithheldVat), CurrencyAttr(currency)),
                new XElement(Cbc + "Percent", Rate(
                    invoice.WithholdingDenominator > 0
                        ? invoice.WithholdingNumerator * 100m / invoice.WithholdingDenominator
                        : 0m)),
                new XElement(Cac + "TaxCategory",
                    new XElement(Cac + "TaxScheme",
                        new XElement(Cbc + "Name", "KDV TEVKIFATI"),
                        new XElement(Cbc + "TaxTypeCode", invoice.WithholdingCode ?? "")))));

    private static XElement BuildLine(LedgerInvoiceItem item, int lineNumber, string currency)
    {
        var line = new XElement(Cac + "InvoiceLine",
            new XElement(Cbc + "ID", lineNumber.ToString(CultureInfo.InvariantCulture)),
            new XElement(Cbc + "InvoicedQuantity", Quantity(item.Quantity),
                new XAttribute("unitCode", MapUnit(item.Unit))),
            new XElement(Cbc + "LineExtensionAmount", Money(item.LineTotal), CurrencyAttr(currency)));

        if (item.Discount > 0)
            line.Add(new XElement(Cac + "AllowanceCharge",
                new XElement(Cbc + "ChargeIndicator", "false"),
                new XElement(Cbc + "Amount", Money(item.Discount), CurrencyAttr(currency))));

        if (item.TaxAmount > 0)
            line.Add(new XElement(Cac + "TaxTotal",
                new XElement(Cbc + "TaxAmount", Money(item.TaxAmount), CurrencyAttr(currency)),
                new XElement(Cac + "TaxSubtotal",
                    new XElement(Cbc + "TaxableAmount", Money(item.LineTotal), CurrencyAttr(currency)),
                    new XElement(Cbc + "TaxAmount", Money(item.TaxAmount), CurrencyAttr(currency)),
                    new XElement(Cbc + "Percent", Rate(item.TaxRate)),
                    new XElement(Cac + "TaxCategory",
                        new XElement(Cac + "TaxScheme",
                            new XElement(Cbc + "Name", "KDV"),
                            new XElement(Cbc + "TaxTypeCode", VatTaxCode))))));

        line.Add(new XElement(Cac + "Item", new XElement(Cbc + "Name", item.Description)));
        line.Add(new XElement(Cac + "Price",
            new XElement(Cbc + "PriceAmount", Money(item.UnitPrice), CurrencyAttr(currency))));

        return line;
    }

    /// <summary>Kuruş → UBL ondalıklı tutar (iki basamak, nokta ayraçlı).</summary>
    private static string Money(long kurus) =>
        (kurus / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    private static string Rate(decimal rate) => rate.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Quantity(decimal quantity) => quantity.ToString("0.####", CultureInfo.InvariantCulture);

    private static XAttribute CurrencyAttr(string currency) => new("currencyID", currency);

    /// <summary>Serbest metin birimi UN/ECE Rec 20 koduna eşler; bilinmeyen birim adet (C62) sayılır.</summary>
    private static string MapUnit(string? unit) => unit?.Trim().ToLowerInvariant() switch
    {
        "kg" => "KGM",
        "g" or "gr" => "GRM",
        "ton" => "TNE",
        "lt" or "l" => "LTR",
        "m" => "MTR",
        "m2" => "MTK",
        "m3" => "MTQ",
        "km" => "KMT",
        "saat" or "sa" => "HUR",
        "gün" => "DAY",
        "paket" => "PK",
        "kutu" => "BX",
        _ => "C62",
    };
}
