namespace Rota.Tests.E2e;

/// <summary>
/// Kritik ekranlar — gerçek tarayıcı duman testi, <b>elle tetiklenir</b>.
///
/// <para>Buradaki ekranlar para hareketi, yasal uygunluk ya da günlük operasyonun durduğu
/// yerler; biri kırıldığında maliyeti en yüksek olanlar.</para>
///
/// <code>dotnet test --filter "FullyQualifiedName~CriticalScreenSmokeTests"</code>
/// </summary>
[TestFixture]
[Explicit("Gerçek tarayıcı gerektirir ve dakikalar sürer; elle tetiklenir.")]
public sealed class CriticalScreenSmokeTests : ScreenSmokeTestBase
{
    protected override (string Route, string Why)[] Screens =>
    [
        ("/dashboard", "herkesin gördüğü açılış ekranı"),
        ("/orders", "sipariş listesi — günlük operasyonun merkezi"),
        ("/dispatch", "iş atama"),
        ("/manifests", "seferler"),
        ("/live-map", "canlı takip; JS interop ve harita yoğun"),
        ("/drivers", "sürücü ana verisi"),
        ("/fleet/driving-hours", "AETR — sefer başlatmayı engelleyebilir"),
        ("/fleet/compliance", "belge uygunluğu — sefer başlatmayı engelleyebilir"),
        ("/credit", "kredi kararı — siparişi engelleyebilir"),
        ("/ledger/current-accounts", "cari bakiye — para"),
        ("/ledger/invoices", "faturalar — para"),
        ("/carrier-settlements", "taşıyıcı hakedişi — para çıkışı"),
        ("/service-rates", "tarifeler — fiyatlandırmanın kaynağı"),
        ("/freight-tariffs", "navlun matrisi — fiyatlandırma"),
        ("/contracts", "sözleşmeler — para ve hukuk"),
    ];

    [Test]
    public Task Kritik_ekranlar_gercek_tarayicida_hatasiz_aciliyor() => SweepAsync();
}
