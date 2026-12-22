using Rota.ClientApp.Services;

namespace Rota.Tests.ClientApp;

/// <summary>
/// Tarayıcının izlediği API bağlantılarının mutlak olması.
///
/// <para><b>Bulunan hata:</b> sözleşme nüshası, ücret pusulası ve mutabakat mektubu
/// düğmeleri göreli yol veriyordu (<c>/int/v1/contracts/{id}/pdf</c> gibi). Bu değer bir
/// <c>&lt;a href&gt;</c>'e konduğu için tarayıcı onu HttpClient'ın taban adresine göre değil
/// <i>sayfanın kaynağına</i> göre çözüyor: bağlantı API'ye değil uygulamanın alan adına
/// gidiyordu.</para>
///
/// <para>Oradaki sonuç sinsiydi: uzantısız yolda SPA yedeği <c>200</c> ile boş uygulama
/// kabuğu döndürüyor, yani sekme açılıyor ama hata görünmüyordu — kullanıcı düğmenin
/// çalışmadığını sanıyordu. Uzantılı <c>letter.pdf</c> yolunda ise <c>404</c> dönüyordu.</para>
///
/// <para>Aynı hata bir kez dosya indirmede düzeltilmiş ama üç PDF düğmesi eski hâlinde
/// kalmıştı; adres kurma tek yere alındı. Test dördünü birden sabitliyor.</para>
/// </summary>
[TestFixture]
public sealed class ApiLinkServiceTests
{
    private const string ApiBase = "https://api.rota.solutions";

    private static readonly Guid Id = Guid.Parse("019fecaa-a4f7-7d1a-9ce3-4270c4e15e0f");

    private static ApiLinkService WithBase(string? baseAddress) => new(new StubFactory(baseAddress));

    private static IEnumerable<TestCaseData> Links()
    {
        yield return new TestCaseData(
                (Func<ApiLinkService, string>)(l => l.ContractPdf(Id)),
                $"/int/v1/contracts/{Id}/pdf")
            .SetName("Sözleşme nüshası");

        yield return new TestCaseData(
                (Func<ApiLinkService, string>)(l => l.PayslipPdf(Id)),
                $"/int/v1/payroll/payslips/{Id}/pdf")
            .SetName("Ücret pusulası");

        yield return new TestCaseData(
                (Func<ApiLinkService, string>)(l => l.ReconciliationLetterPdf(Id)),
                $"/int/v1/reconciliations/{Id}/letter.pdf")
            .SetName("Mutabakat mektubu");

        yield return new TestCaseData(
                (Func<ApiLinkService, string>)(l => l.FileDownload(Id)),
                $"/int/v1/files/{Id}/download")
            .SetName("Dosya indirme");
    }

    [TestCaseSource(nameof(Links))]
    public void Baglanti_api_tabaniyla_mutlak_kuruluyor(Func<ApiLinkService, string> link, string path)
    {
        var url = link(WithBase(ApiBase));

        Assert.Multiple(() =>
        {
            Assert.That(Uri.IsWellFormedUriString(url, UriKind.Absolute), Is.True,
                "göreli adres tarayıcıda uygulamanın alan adına çözülür");
            Assert.That(url, Is.EqualTo(ApiBase + path));
        });
    }

    [TestCaseSource(nameof(Links))]
    public void Taban_adres_yoksa_goreli_adrese_dusuluyor(
        Func<ApiLinkService, string> link, string path)
    {
        // Yanlış bir mutlak adres uydurmaktansa göreli kalmak yeğ: en azından
        // yapılandırma hatası olduğu belli olur.
        Assert.That(link(WithBase(null)), Is.EqualTo(path));
    }

    [Test]
    public void Taban_adresteki_alt_yol_korunuyor()
    {
        // API bir alt yolda sunulduğunda (ters vekil arkasında yaygın) bağlantı onu
        // düşürmemeli; kök yola giden istek 404 olurdu.
        var url = WithBase("https://rota.solutions/api/").ContractPdf(Id);

        Assert.That(url, Does.StartWith("https://rota.solutions/"));
    }

    private sealed class StubFactory(string? baseAddress) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new()
        {
            BaseAddress = baseAddress is null ? null : new Uri(baseAddress),
        };
    }
}
