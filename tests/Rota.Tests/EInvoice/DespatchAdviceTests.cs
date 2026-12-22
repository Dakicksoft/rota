using System.Xml.Linq;
using Rota.Domain.Entities;
using Rota.Infrastructure.EInvoice;

namespace Rota.Tests.EInvoice;

/// <summary>
/// e-İrsaliye belge kuralları ve UBL-TR 1.2 çıktısı. GİB reddi pahalı olduğu için şemanın
/// zorunlu alanları ve belge değişmezleri burada sabitleniyor.
/// </summary>
[TestFixture]
public sealed class DespatchAdviceTests
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    private static readonly DateTime Despatched = new(2026, 8, 7, 14, 30, 0, DateTimeKind.Utc);

    private static DespatchAdvice NewAdvice(string? customerVkn = "1234567802", string? customerTckn = null)
    {
        var advice = DespatchAdvice.Create(
            DespatchAdvice.BuildNumber(2026, 42), Despatched,
            "Rota Lojistik A.Ş.", "1234567801",
            "Alıcı Ticaret Ltd.", customerVkn, customerTckn);

        advice.SetSupplierAddress("Kadıköy VD", "Bağdat Cad. 1", "Kadıköy", "İstanbul");
        advice.SetCustomerAddress(null, "Atatürk Bul. 5", "Çankaya", "Ankara");
        advice.SetTransport("34 ABC 123", "Ahmet", "Yılmaz", "12345678901", trailerPlate: "34 XY 9876");
        return advice;
    }

    private static List<DespatchAdviceLine> NewLines(Guid adviceId) =>
    [
        DespatchAdviceLine.Create(adviceId, 1, "Palet — beyaz eşya", 4, "palet", sku: "BE-001"),
        DespatchAdviceLine.Create(adviceId, 2, "Koli — aksesuar", 12, "koli"),
    ];

    // ── Numara ve kimlik ────────────────────────────────────────────────────────

    [Test]
    public void Number_follows_gib_format()
    {
        // GİB biçimi: 3 harf seri + 4 hane yıl + 9 hane sıra = 16 karakter.
        var number = DespatchAdvice.BuildNumber(2026, 42);

        Assert.Multiple(() =>
        {
            Assert.That(number, Is.EqualTo("RTI2026000000042"));
            Assert.That(number, Has.Length.EqualTo(16));
        });
    }

    [Test]
    public void Create_requires_customer_identity()
    {
        // Kimliksiz belgeyi GİB reddeder; hatayı entegratöre kadar taşımanın anlamı yok.
        Assert.Throws<ArgumentException>(() => DespatchAdvice.Create(
            "RTI2026000000001", Despatched, "Gönderen", "1234567801", "Alıcı"));
    }

    [Test]
    public void Plate_is_normalised()
    {
        var advice = NewAdvice();

        // GİB plakayı boşluksuz büyük harf bekler.
        Assert.Multiple(() =>
        {
            Assert.That(advice.VehiclePlate, Is.EqualTo("34ABC123"));
            Assert.That(advice.TrailerPlate, Is.EqualTo("34XY9876"));
        });
    }

    // ── Gönderim ön koşulları ───────────────────────────────────────────────────

    [Test]
    public void Cannot_send_without_plate_or_driver()
    {
        var advice = DespatchAdvice.Create(
            "RTI2026000000001", Despatched, "Gönderen", "1234567801", "Alıcı", "1234567802");

        Assert.That(advice.CanSend(), Does.Contain("plaka"), "plakasız gönderim engellenmeli");

        advice.SetTransport("34ABC123", null, null, null);
        Assert.That(advice.CanSend(), Does.Contain("Şoför adı"), "şoförsüz gönderim engellenmeli");

        advice.SetTransport("34ABC123", "Ahmet", "Yılmaz", null);
        Assert.That(advice.CanSend(), Does.Contain("TCKN"), "TCKN'siz gönderim engellenmeli");

        advice.SetTransport("34ABC123", "Ahmet", "Yılmaz", "12345678901");
        Assert.That(advice.CanSend(), Is.Null, "eksiksiz belge gönderilebilmeli");
    }

    [Test]
    public void Sent_advice_is_frozen()
    {
        var advice = NewAdvice();
        advice.MarkSent(Despatched);

        Assert.Multiple(() =>
        {
            Assert.That(() => advice.SetTransport("06XYZ99", "Veli", "Kaya", "10987654321"),
                Throws.InvalidOperationException, "gönderilmiş belgenin taşıma bilgisi değişemez");
            Assert.That(advice.Cancel, Throws.InvalidOperationException,
                "gönderilmiş belge sistemden iptal edilemez — iptal GİB üzerinden yapılır");
            Assert.That(advice.CanSend(), Does.Contain("zaten gönderilmiş"));
        });
    }

    [Test]
    public void Cancelled_advice_cannot_be_sent()
    {
        var advice = NewAdvice();
        advice.Cancel();

        Assert.That(advice.CanSend(), Does.Contain("İptal"));
    }

    // ── UBL-TR çıktısı ──────────────────────────────────────────────────────────

    [Test]
    public void Xml_carries_mandatory_header_fields()
    {
        var advice = NewAdvice();
        var root = UblTrDespatchAdviceBuilder.Build(advice, NewLines(advice.Id)).Root!;

        Assert.Multiple(() =>
        {
            Assert.That(root.Name.LocalName, Is.EqualTo("DespatchAdvice"));
            Assert.That(root.Element(Cbc + "CustomizationID")?.Value, Is.EqualTo("TR1.2"));
            Assert.That(root.Element(Cbc + "ProfileID")?.Value, Is.EqualTo("TEMELIRSALIYE"));
            Assert.That(root.Element(Cbc + "DespatchAdviceTypeCode")?.Value, Is.EqualTo("SEVK"));
            Assert.That(root.Element(Cbc + "UUID")?.Value, Is.EqualTo(advice.Ettn.ToString()));
            Assert.That(root.Element(Cbc + "IssueDate")?.Value, Is.EqualTo("2026-08-07"));
            // Sevk saati faturada yok, irsaliyede zorunlu.
            Assert.That(root.Element(Cbc + "IssueTime")?.Value, Is.EqualTo("14:30:00"));
            Assert.That(root.Element(Cbc + "LineCountNumeric")?.Value, Is.EqualTo("2"));
        });
    }

    [Test]
    public void Xml_uses_despatch_party_names_not_invoice_ones()
    {
        var advice = NewAdvice();
        var root = UblTrDespatchAdviceBuilder.Build(advice, NewLines(advice.Id)).Root!;

        // İrsaliyede taraf adları faturadakinden farklı; karıştırılırsa şema doğrulaması patlar.
        Assert.Multiple(() =>
        {
            Assert.That(root.Element(Cac + "DespatchSupplierParty"), Is.Not.Null);
            Assert.That(root.Element(Cac + "DeliveryCustomerParty"), Is.Not.Null);
            Assert.That(root.Element(Cac + "AccountingSupplierParty"), Is.Null);
            Assert.That(root.Element(Cac + "AccountingCustomerParty"), Is.Null);
        });
    }

    [Test]
    public void Xml_has_no_monetary_totals()
    {
        var advice = NewAdvice();
        var root = UblTrDespatchAdviceBuilder.Build(advice, NewLines(advice.Id)).Root!;

        // Sevk irsaliyesi malın hareketini belgeler, bedelini değil.
        Assert.Multiple(() =>
        {
            Assert.That(root.Element(Cac + "LegalMonetaryTotal"), Is.Null);
            Assert.That(root.Element(Cac + "TaxTotal"), Is.Null);
        });
    }

    [Test]
    public void Xml_carries_plate_and_driver()
    {
        var advice = NewAdvice();
        var root = UblTrDespatchAdviceBuilder.Build(advice, NewLines(advice.Id)).Root!;
        var shipment = root.Element(Cac + "Shipment")!;
        var stage = shipment.Element(Cac + "ShipmentStage")!;

        var driver = stage.Element(Cac + "DriverPerson")!;

        Assert.Multiple(() =>
        {
            Assert.That(stage.Element(Cbc + "TransportModeCode")?.Value, Is.EqualTo("3"), "karayolu");
            Assert.That(
                stage.Element(Cac + "TransportMeans")!.Element(Cac + "RoadTransport")!
                    .Element(Cbc + "LicensePlateID")?.Value,
                Is.EqualTo("34ABC123"));
            Assert.That(driver.Element(Cbc + "FirstName")?.Value, Is.EqualTo("Ahmet"));
            Assert.That(driver.Element(Cbc + "FamilyName")?.Value, Is.EqualTo("Yılmaz"));
            Assert.That(driver.Element(Cbc + "NationalityID")?.Attribute("schemeID")?.Value, Is.EqualTo("TCKN"));
        });
    }

    [Test]
    public void Trailer_is_a_separate_shipment_stage()
    {
        var advice = NewAdvice();
        var root = UblTrDespatchAdviceBuilder.Build(advice, NewLines(advice.Id)).Root!;
        var stages = root.Element(Cac + "Shipment")!.Elements(Cac + "ShipmentStage").ToList();

        // Tek aşamada iki LicensePlateID kabul edilmiyor; dorse ayrı aşama olmalı.
        Assert.Multiple(() =>
        {
            Assert.That(stages, Has.Count.EqualTo(2));
            Assert.That(
                stages[1].Element(Cac + "TransportMeans")!.Element(Cac + "RoadTransport")!
                    .Element(Cbc + "LicensePlateID")?.Value,
                Is.EqualTo("34XY9876"));
        });
    }

    [Test]
    public void Individual_customer_is_identified_by_tckn()
    {
        var advice = DespatchAdvice.Create(
            "RTI2026000000002", Despatched, "Gönderen", "1234567801",
            "Ayşe Demir", customerVkn: null, customerTckn: "12345678901");

        var root = UblTrDespatchAdviceBuilder.Build(advice, NewLines(advice.Id)).Root!;
        var id = root.Element(Cac + "DeliveryCustomerParty")!
            .Element(Cac + "Party")!.Element(Cac + "PartyIdentification")!.Element(Cbc + "ID")!;

        Assert.Multiple(() =>
        {
            Assert.That(id.Attribute("schemeID")?.Value, Is.EqualTo("TCKN"));
            Assert.That(id.Value, Is.EqualTo("12345678901"));
        });
    }

    [Test]
    public void Lines_map_units_to_unece_codes()
    {
        var advice = NewAdvice();
        var root = UblTrDespatchAdviceBuilder.Build(advice, NewLines(advice.Id)).Root!;
        var lines = root.Elements(Cac + "DespatchLine").ToList();

        Assert.Multiple(() =>
        {
            Assert.That(lines, Has.Count.EqualTo(2));
            // palet → PF, koli → PK (UN/ECE Rec 20)
            Assert.That(lines[0].Element(Cbc + "DeliveredQuantity")?.Attribute("unitCode")?.Value, Is.EqualTo("PF"));
            Assert.That(lines[1].Element(Cbc + "DeliveredQuantity")?.Attribute("unitCode")?.Value, Is.EqualTo("PK"));
            Assert.That(lines[0].Element(Cbc + "DeliveredQuantity")?.Value, Is.EqualTo("4"));
        });
    }

    [Test]
    public void Line_rejects_non_positive_quantity()
    {
        Assert.Throws<ArgumentException>(() =>
            DespatchAdviceLine.Create(Guid.CreateVersion7(), 1, "Koli", 0));
    }
}
