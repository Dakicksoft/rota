namespace Rota.Tests.E2e;

/// <summary>
/// Finans ve muhasebe ekranları — gerçek tarayıcı duman testi, <b>elle tetiklenir</b>.
///
/// <para>Liste uygulamanın kendi menü gruplarından (<c>NavbarMenu</c> → Finans, Muhasebe)
/// alındı; kendi kafamdan bir gruplama uydurmak, kullanıcının gördüğü yapıyla test edilenin
/// ayrışması demekti. Kritik listede zaten bulunan cari hesaplar, cari risk, faturalar ve
/// taşıyıcı hakedişleri burada tekrarlanmıyor.</para>
///
/// <para><b>Neden ayrı grup:</b> hepsini tek teste yığmak doğrusal olarak yavaşlatır ve bir
/// ekranın kırılması diğerlerinin sonucunu gölgeler. Ayrı grup ayrı tetiklenebilir.</para>
///
/// <code>dotnet test --filter "FullyQualifiedName~AccountingScreenSmokeTests"</code>
/// </summary>
[TestFixture]
[Explicit("Gerçek tarayıcı gerektirir ve dakikalar sürer; elle tetiklenir.")]
public sealed class AccountingScreenSmokeTests : ScreenSmokeTestBase
{
    protected override (string Route, string Why)[] Screens =>
    [
        // ── Finans ──────────────────────────────────────────────────────────
        ("/ledger/banking", "banka ekstresi ve eşleştirme — para girişi/çıkışı"),
        ("/ledger/instruments", "çek ve senet — vadeli tahsilat"),
        ("/ledger/reconciliation", "mutabakat — karşı tarafla tutar teyidi"),
        ("/ledger/fx", "döviz ve kur farkı — yabancı para değerlemesi"),

        // ── Muhasebe ────────────────────────────────────────────────────────
        ("/ledger/accounts", "hesap planı — tüm kayıtların dayandığı yapı"),
        ("/despatch-advices", "e-İrsaliye — yasal belge"),
        ("/expenses", "masraf fişi ve avans — para çıkışı"),
        ("/ledger/assets", "sabit kıymet ve amortisman"),
        ("/ledger/periods", "dönem ve kapanış — kapanmış döneme kayıt engeli"),
        ("/ledger/tax", "KDV ve şüpheli alacak — beyan"),
        ("/ledger/reports", "mali raporlar — mizan, bilanço"),
        ("/profitability", "sefer kârlılığı — maliyet/gelir eşleşmesi"),
    ];

    [Test]
    public Task Muhasebe_ekranlari_gercek_tarayicida_hatasiz_aciliyor() => SweepAsync();
}
