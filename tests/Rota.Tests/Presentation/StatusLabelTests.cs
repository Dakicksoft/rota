using System.Text.Json;
using Rota.Application.Features.Orders;
using Rota.Domain.Common;
using Rota.Domain.Flow;

namespace Rota.Tests.Presentation;

/// <summary>
/// Durum etiketleri.
///
/// <para>Ekranlarda <c>dispatched</c>, <c>completed</c>, <c>available</c> gibi ham kodlar
/// görünüyordu. Kod kullanıcıya hiçbir şey anlatmaz ve İngilizce bilmeyeni tamamen
/// dışarıda bırakır.</para>
/// </summary>
[TestFixture]
public sealed class StatusLabelTests
{
    [TestCase("created", "Oluşturuldu")]
    [TestCase("dispatched", "Sevk edildi")]
    [TestCase("started", "Yola çıktı")]
    [TestCase("completed", "Teslim edildi")]
    [TestCase("canceled", "İptal edildi")]
    public void Siparis_durumu_turkceye_cevrilir(string kod, string beklenen) =>
        Assert.That(OrderFlow.Label(kod), Is.EqualTo(beklenen));

    [Test]
    public void Magaza_akisina_ozgu_durumlar_da_cevrilir()
    {
        // "accepted" yalnız mağaza akışında var; taşıma akışında bulunamayınca oraya
        // düşülmeli, ham kod dönmemeli.
        Assert.That(OrderFlow.Label("accepted"), Is.EqualTo("Onaylandı"));
        Assert.That(OrderFlow.Label("preparing"), Is.EqualTo("Hazırlanıyor"));
    }

    [Test]
    public void Iki_akista_ortak_kod_tasima_karsiligini_alir()
    {
        // Tip bilinmiyorsa taşıma akışı asıl iş sayılıyor.
        // "dispatched" taşımada "Sevk edildi", mağazada "Kuryeye verildi".
        Assert.That(OrderFlow.Label("dispatched"), Is.EqualTo("Sevk edildi"));
    }

    [Test]
    public void Ortak_kod_siparis_tipine_gore_cozuluyor()
    {
        // Aynı kod iki akışta başka şey anlatıyor. Tipi vermeden çözmek, müşterinin
        // kendi sipariş listesinde taşıma diliyle konuşmak demekti: mağazadan aldığı
        // sipariş "Oluşturuldu" görünüyordu, "Sipariş alındı" değil.
        Assert.Multiple(() =>
        {
            Assert.That(OrderFlow.Label("created", "storefront"), Is.EqualTo("Sipariş alındı"));
            Assert.That(OrderFlow.Label("created", "delivery"), Is.EqualTo("Oluşturuldu"));

            Assert.That(OrderFlow.Label("dispatched", "storefront"), Is.EqualTo("Kuryeye verildi"));
            Assert.That(OrderFlow.Label("dispatched", "delivery"), Is.EqualTo("Sevk edildi"));

            // Mağaza akışında olmayan kod, taşıma akışından çözülmeye devam ediyor.
            Assert.That(OrderFlow.Label("started", "storefront"), Is.EqualTo("Yolda"));
        });
    }

    [Test]
    public void Magaza_siparisi_tipi_de_cevriliyor()
    {
        // Ödeme akışı siparişi "storefront" tipiyle açıyor; çevrilmezse müşteri kendi
        // listesinde ham İngilizce kodu görüyordu.
        Assert.That(OrderFlow.TypeLabel("storefront"), Is.EqualTo("Mağaza siparişi"));
    }

    [Test]
    public void Dto_durum_etiketini_kendi_tipiyle_cozuyor()
    {
        // Asıl regresyon burada yakalanır: DTO tipi geçirmeyi bırakırsa ekran yine
        // yanlış etiketi gösterir ama OrderFlow testleri yeşil kalırdı.
        var magaza = new OrderDto(Guid.NewGuid(), "order_x", "storefront", "created",
            null, null, null, null, false, null, null);

        var tasima = magaza with { Type = "delivery" };

        Assert.Multiple(() =>
        {
            Assert.That(magaza.StatusLabel, Is.EqualTo("Sipariş alındı"));
            Assert.That(magaza.TypeLabel, Is.EqualTo("Mağaza siparişi"));
            Assert.That(tasima.StatusLabel, Is.EqualTo("Oluşturuldu"));
        });
    }

    [TestCase("DISPATCHED")]
    [TestCase("  dispatched  ")]
    public void Buyuk_harf_ve_bosluk_sorun_cikarmaz(string kod) =>
        Assert.That(OrderFlow.Label(kod), Is.EqualTo("Sevk edildi"));

    [Test]
    public void Taninmayan_kod_oldugu_gibi_doner()
    {
        // Uydurma bir çeviri, yanlış bir çeviridir: bilinmeyen kod görünür kalsın ki
        // eksik olduğu fark edilsin.
        Assert.That(OrderFlow.Label("beklenmeyen-durum"), Is.EqualTo("beklenmeyen-durum"));
        Assert.That(OrderFlow.Label(null), Is.Empty);
    }

    [TestCase("delivery", "Teslimat")]
    [TestCase("pickup", "Alım")]
    [TestCase("return", "İade")]
    public void Siparis_tipi_turkceye_cevrilir(string tip, string beklenen) =>
        Assert.That(OrderFlow.TypeLabel(tip), Is.EqualTo(beklenen));

    [Test]
    public void Gevsek_sozlukler_de_cevrilir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(StatusLabels.Vehicle("available"), Is.EqualTo("Müsait"));
            Assert.That(StatusLabels.Vehicle("Available"), Is.EqualTo("Müsait"));
            Assert.That(StatusLabels.Driver("driving"), Is.EqualTo("Direksiyonda"));
            Assert.That(StatusLabels.Issue("resolved"), Is.EqualTo("Çözüldü"));
            Assert.That(StatusLabels.FuelReport("pending"), Is.EqualTo("Onay bekliyor"));
            Assert.That(StatusLabels.Fleet("active"), Is.EqualTo("Etkin"));
            Assert.That(StatusLabels.ContactType("customer"), Is.EqualTo("Müşteri"));
        });
    }

    [Test]
    public void Etiket_json_ciktisina_giriyor()
    {
        // Etiket hesaplanan bir özellik; DTO'nun yapıcısında yer almıyor. Serileştirme
        // onu atlarsa panel yine ham kod gösterirdi — düzeltmenin tamamı buna bağlı.
        var dto = new OrderDto(
            Guid.NewGuid(), "order_x", "delivery", "dispatched",
            null, null, null, null, true, null, null);

        var json = JsonSerializer.Serialize(dto, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });

        Assert.Multiple(() =>
        {
            Assert.That(json, Does.Contain("\"statusLabel\":\"Sevk edildi\""));
            Assert.That(json, Does.Contain("\"typeLabel\":\"Teslimat\""));
        });
    }
}
