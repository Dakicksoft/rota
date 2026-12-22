using System.Text.Json;
using System.Text.Json.Serialization;
using Rota.Api.Endpoints;
using Rota.Application.Common.Reporting;
using Rota.Application.Features.Reporting;

namespace Rota.Tests.Reports;

/// <summary>
/// Tarifin sunucu → istemci → sunucu yolculuğu.
///
/// <para><b>Bulunan sorun:</b> tarif yanıtta JSON <i>dizesi</i> olarak gidiyordu; istemci onu
/// olduğu gibi geri gönderince uçtaki <c>JsonElement</c> bir nesne değil dize oluyordu ve
/// <c>Deserialize</c> düşüyordu. Sonuç: rapor ekranda görünüyor ama "kaydet", "Excel" ve "PDF"
/// sessizce başarısız oluyordu — üç düğme birden, tek bir tip uyuşmazlığı yüzünden.</para>
///
/// <para>Bu test sözleşmeyi iki uçtan da bağlar: yanıtı API'nin ayarlarıyla yazar, istemcinin
/// ayarlarıyla okur, istemcinin gönderdiği gövdeyi kurar ve ucun onu çözebildiğini doğrular.</para>
/// </summary>
[TestFixture]
public sealed class AiReportWireContractTests
{
    /// <summary>Rota.Api/Program.cs'deki <c>ConfigureHttpJsonOptions</c> ile aynı.</summary>
    private static readonly JsonSerializerOptions Api = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary><c>HttpClient.PostAsJsonAsync</c> / <c>ReadFromJsonAsync</c> varsayılanı.</summary>
    private static readonly JsonSerializerOptions Client = new(JsonSerializerDefaults.Web);

    private static readonly ReportSpec Spec = new(
        Dataset: "invoices",
        Filters: [new ReportFilter("currency", ReportOperators.Equal, "TRY")],
        DateField: "issueDate",
        Range: ReportRanges.Last30Days,
        GroupBy: ["customerName"],
        Measures: ["revenue"],
        SortBy: "revenue",
        Limit: 10,
        Chart: ReportCharts.Bar);

    [Test]
    public void Tarif_istemciden_geri_dondugunde_cozulebiliyor()
    {
        var answer = new AiReportAnswer(
            true,
            new ReportResult(true, "invoices", "Satış faturaları"),
            ReportSpecJson.ToElement(Spec),
            "Son 30 günde ciroya göre ilk 10 müşteri.");

        // 1) Sunucu yanıtı yazar, 2) istemci okur.
        var wire = JsonSerializer.Serialize(answer, Api);
        var received = JsonSerializer.Deserialize<ClientAnswer>(wire, Client);

        Assert.That(received?.Spec, Is.Not.Null, "istemci tarifi okuyamadı");
        Assert.That(received!.Spec!.Value.ValueKind, Is.EqualTo(JsonValueKind.Object),
            "tarif dize olarak taşınırsa uç onu nesne diye çözemez");

        // 3) İstemci tarifi geri gönderir, 4) uç gövdeyi çözer.
        var body = JsonSerializer.Serialize(new { spec = received.Spec }, Client);
        var request = JsonSerializer.Deserialize<AiReportingEndpointRegistrar.SpecRequest>(body, Api);

        var parsed = ReportSpecJson.Deserialize(request!.Spec.GetRawText());

        Assert.That(parsed, Is.Not.Null, "uç istemciden gelen tarifi çözemedi");
        Assert.Multiple(() =>
        {
            Assert.That(parsed!.Dataset, Is.EqualTo("invoices"));
            Assert.That(parsed.Range, Is.EqualTo(ReportRanges.Last30Days));
            Assert.That(parsed.Measures, Is.EquivalentTo(new[] { "revenue" }));
            Assert.That(parsed.Filters, Has.Count.EqualTo(1));
            Assert.That(parsed.Filters![0].Value, Is.EqualTo("TRY"));
            Assert.That(parsed.Limit, Is.EqualTo(10));
        });
    }

    [Test]
    public void Kaydetme_govdesi_de_ayni_tarifi_tasir()
    {
        var element = ReportSpecJson.ToElement(Spec);

        var body = JsonSerializer.Serialize(
            new { title = "İlk 10 müşteri", spec = element, question = "en çok ciro", chart = "bar", isShared = false },
            Client);

        var request = JsonSerializer.Deserialize<AiReportingEndpointRegistrar.SaveRequest>(body, Api);
        var parsed = ReportSpecJson.Deserialize(request!.Spec.GetRawText());

        Assert.That(parsed?.Dataset, Is.EqualTo("invoices"));
        Assert.That(request.Title, Is.EqualTo("İlk 10 müşteri"));
    }

    /// <summary>İstemcideki DTO'nun bu teste yeten kadarı — istemci derlemesine bağımlılık kurmadan.</summary>
    private sealed record ClientAnswer(bool Success, JsonElement? Spec, string? Explanation);
}
