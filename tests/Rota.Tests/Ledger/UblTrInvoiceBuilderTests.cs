using System.Xml.Linq;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Infrastructure.EInvoice;

namespace Rota.Tests.Ledger;

[TestFixture]
public sealed class UblTrInvoiceBuilderTests
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    private static readonly EInvoiceSupplier Supplier = new(
        "1234567890", "Rota Lojistik A.Ş.", "Kadıköy", "Bağdat Cad. 1", "Kadıköy", "İstanbul", "34710");

    private static readonly Guid Ettn = Guid.Parse("019fbd3b-0234-702c-87c8-97058b56573c");

    private static (LedgerInvoice Invoice, List<LedgerInvoiceItem> Items) BuildInvoice(
        params (string Desc, long UnitPrice, decimal Qty, decimal Vat, long Discount)[] lines)
    {
        var invoice = LedgerInvoice.Create(
            "RTA2026000042", new DateOnly(2026, 5, 20), dueDate: new DateOnly(2026, 6, 3));

        var items = lines
            .Select((l, i) => LedgerInvoiceItem.Create(
                invoice.Id, l.Desc, l.UnitPrice, l.Qty, l.Vat, l.Discount, "kg", i + 1))
            .ToList();

        invoice.Recalculate(items);
        return (invoice, items);
    }

    private static XElement Build(EInvoiceScenario scenario = EInvoiceScenario.EArsiv, EInvoiceCustomer? customer = null)
    {
        var (invoice, items) = BuildInvoice(
            ("Taşıma hizmeti", 10_000, 2, 20m, 0),   // 20.000 + 4.000 KDV
            ("Gıda kolisi", 5_000, 1, 10m, 500));    // 4.500 + 450 KDV

        return UblTrInvoiceBuilder.Build(
            invoice, items, Supplier,
            customer ?? new EInvoiceCustomer("Ayşe Yılmaz", Tckn: "12345678901", City: "İstanbul"),
            scenario, Ettn).Root!;
    }

    [Test]
    public void Document_declares_ubl_tr_customization()
    {
        var root = Build();

        Assert.Multiple(() =>
        {
            Assert.That(root.Element(Cbc + "UBLVersionID")?.Value, Is.EqualTo("2.1"));
            Assert.That(root.Element(Cbc + "CustomizationID")?.Value, Is.EqualTo("TR1.2"));
            Assert.That(root.Element(Cbc + "InvoiceTypeCode")?.Value, Is.EqualTo("SATIS"));
        });
    }

    [Test]
    public void Profile_reflects_the_scenario()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Build(EInvoiceScenario.EFatura).Element(Cbc + "ProfileID")?.Value, Is.EqualTo("TICARIFATURA"));
            Assert.That(Build(EInvoiceScenario.EArsiv).Element(Cbc + "ProfileID")?.Value, Is.EqualTo("EARSIVFATURA"));
        });
    }

    [Test]
    public void Ettn_and_number_are_carried_into_the_document()
    {
        var root = Build();

        Assert.Multiple(() =>
        {
            Assert.That(root.Element(Cbc + "UUID")?.Value, Is.EqualTo(Ettn.ToString()));
            Assert.That(root.Element(Cbc + "ID")?.Value, Is.EqualTo("RTA2026000042"));
            Assert.That(root.Element(Cbc + "IssueDate")?.Value, Is.EqualTo("2026-05-20"));
        });
    }

    [Test]
    public void Amounts_are_written_as_decimals_not_kurus()
    {
        var totals = Build().Element(Cac + "LegalMonetaryTotal")!;

        Assert.Multiple(() =>
        {
            // Ara toplam 24.500 kuruş → 245,00
            Assert.That(totals.Element(Cbc + "TaxExclusiveAmount")?.Value, Is.EqualTo("245.00"));
            // Genel toplam 24.500 + 4.450 = 28.950 kuruş → 289,50
            Assert.That(totals.Element(Cbc + "TaxInclusiveAmount")?.Value, Is.EqualTo("289.50"));
            Assert.That(totals.Element(Cbc + "PayableAmount")?.Value, Is.EqualTo("289.50"));
            Assert.That(totals.Element(Cbc + "AllowanceTotalAmount")?.Value, Is.EqualTo("5.00"));
        });
    }

    [Test]
    public void Currency_attribute_is_set_on_monetary_values()
    {
        var payable = Build().Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!;

        Assert.That(payable.Attribute("currencyID")?.Value, Is.EqualTo("TRY"));
    }

    [Test]
    public void Vat_is_grouped_into_one_subtotal_per_rate()
    {
        var taxTotal = Build().Element(Cac + "TaxTotal")!;
        var subtotals = taxTotal.Elements(Cac + "TaxSubtotal").ToList();

        Assert.Multiple(() =>
        {
            Assert.That(subtotals, Has.Count.EqualTo(2), "%20 ve %10 için ayrı alt toplam");
            Assert.That(taxTotal.Element(Cbc + "TaxAmount")?.Value, Is.EqualTo("44.50"));

            var rates = subtotals.Select(s => s.Element(Cbc + "Percent")?.Value).ToList();
            Assert.That(rates, Does.Contain("10"));
            Assert.That(rates, Does.Contain("20"));

            // KDV vergi kodu GİB'de 0015 olmalı.
            var codes = subtotals
                .Select(s => s.Element(Cac + "TaxCategory")?.Element(Cac + "TaxScheme")?.Element(Cbc + "TaxTypeCode")?.Value)
                .Distinct().ToList();
            Assert.That(codes, Is.EquivalentTo(new[] { "0015" }));
        });
    }

    [Test]
    public void Individual_customer_is_identified_by_tckn()
    {
        var id = Build(customer: new EInvoiceCustomer("Ayşe Yılmaz", Tckn: "12345678901"))
            .Element(Cac + "AccountingCustomerParty")!
            .Element(Cac + "Party")!
            .Element(Cac + "PartyIdentification")!
            .Element(Cbc + "ID")!;

        Assert.Multiple(() =>
        {
            Assert.That(id.Attribute("schemeID")?.Value, Is.EqualTo("TCKN"));
            Assert.That(id.Value, Is.EqualTo("12345678901"));
        });
    }

    [Test]
    public void Corporate_customer_is_identified_by_vkn()
    {
        var id = Build(customer: new EInvoiceCustomer("Anadolu Kargo A.Ş.", Vkn: "9876543210"))
            .Element(Cac + "AccountingCustomerParty")!
            .Element(Cac + "Party")!
            .Element(Cac + "PartyIdentification")!
            .Element(Cbc + "ID")!;

        Assert.Multiple(() =>
        {
            Assert.That(id.Attribute("schemeID")?.Value, Is.EqualTo("VKN"));
            Assert.That(id.Value, Is.EqualTo("9876543210"));
        });
    }

    [Test]
    public void Customer_without_identifier_still_produces_valid_party()
    {
        var party = Build(customer: new EInvoiceCustomer("Nihai Tüketici"))
            .Element(Cac + "AccountingCustomerParty")!
            .Element(Cac + "Party")!;

        Assert.Multiple(() =>
        {
            Assert.That(party.Element(Cac + "PartyIdentification"), Is.Null, "Kimlik yoksa eleman hiç yazılmaz.");
            Assert.That(party.Element(Cac + "PartyName")?.Element(Cbc + "Name")?.Value, Is.EqualTo("Nihai Tüketici"));
        });
    }

    [Test]
    public void Supplier_is_identified_by_vkn()
    {
        var id = Build()
            .Element(Cac + "AccountingSupplierParty")!
            .Element(Cac + "Party")!
            .Element(Cac + "PartyIdentification")!
            .Element(Cbc + "ID")!;

        Assert.Multiple(() =>
        {
            Assert.That(id.Attribute("schemeID")?.Value, Is.EqualTo("VKN"));
            Assert.That(id.Value, Is.EqualTo("1234567890"));
        });
    }

    [Test]
    public void Lines_are_numbered_and_carry_unit_codes()
    {
        var lines = Build().Elements(Cac + "InvoiceLine").ToList();

        Assert.Multiple(() =>
        {
            Assert.That(lines, Has.Count.EqualTo(2));
            Assert.That(lines[0].Element(Cbc + "ID")?.Value, Is.EqualTo("1"));
            Assert.That(lines[1].Element(Cbc + "ID")?.Value, Is.EqualTo("2"));

            // "kg" → UN/ECE Rec 20 kodu KGM
            Assert.That(lines[0].Element(Cbc + "InvoicedQuantity")?.Attribute("unitCode")?.Value, Is.EqualTo("KGM"));
            Assert.That(lines[0].Element(Cbc + "InvoicedQuantity")?.Value, Is.EqualTo("2"));
        });
    }

    [Test]
    public void Discounted_line_carries_an_allowance()
    {
        var secondLine = Build().Elements(Cac + "InvoiceLine").ElementAt(1);
        var allowance = secondLine.Element(Cac + "AllowanceCharge")!;

        Assert.Multiple(() =>
        {
            Assert.That(allowance.Element(Cbc + "ChargeIndicator")?.Value, Is.EqualTo("false"), "İskonto (charge değil)");
            Assert.That(allowance.Element(Cbc + "Amount")?.Value, Is.EqualTo("5.00"));
        });
    }

    [Test]
    public void Zero_rated_invoice_omits_the_tax_total()
    {
        var (invoice, items) = BuildInvoice(("İstisna hizmet", 10_000, 1, 0m, 0));

        var root = UblTrInvoiceBuilder.Build(
            invoice, items, Supplier, new EInvoiceCustomer("Müşteri"), EInvoiceScenario.EArsiv, Ettn).Root!;

        Assert.Multiple(() =>
        {
            Assert.That(root.Element(Cac + "TaxTotal"), Is.Null, "KDV yoksa TaxTotal yazılmaz.");
            Assert.That(root.Element(Cac + "LegalMonetaryTotal")?.Element(Cbc + "PayableAmount")?.Value,
                Is.EqualTo("100.00"));
        });
    }

    [Test]
    public void Line_count_matches_the_items()
    {
        Assert.That(Build().Element(Cbc + "LineCountNumeric")?.Value, Is.EqualTo("2"));
    }
}
