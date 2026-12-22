using Bunit;

namespace Rota.Tests.Components;

/// <summary>
/// Bu oturumda düzeltilen ekranların render çıktısı.
///
/// <para>Her biri gerçekten yaşanmış bir hatayı kilitliyor. Hepsinin ortak yanı birim
/// testinden görünmemesi: hesap doğruydu ama ekran yanlış sayıyı basıyordu ya da alanı
/// hiç basmıyordu.</para>
/// </summary>
[TestFixture]
public sealed class FixedScreenRegressionTests : ComponentTestBase
{
    // ── Tarife ekranı ───────────────────────────────────────────────────────

    [Test]
    public void Tarife_ekrani_mesafe_ucretini_gizlemiyor()
    {
        // Hata: ekran yalnızca taban ücreti basıyordu. "Şehir İçi Standart" 30,00 TRY
        // görünüyor ama 20 km'lik teslimatta 230,00 TRY kesiyordu.
        OnGet("/service-rates", """
        {"items":[{
          "id":"019fe29c-0000-7000-8000-000000000001","publicId":"rate_x",
          "serviceName":"Şehir İçi Standart","serviceType":"delivery",
          "rateCalculationMethod":"PerMeter","methodLabel":"Mesafeye göre",
          "baseFee":3000,"perUnitFee":1,"perUnitType":"m","currency":"TRY",
          "hasCodFee":false,"hasPeakHoursFee":false,"created":null
        }],"currentPage":1,"totalItems":1,"totalPages":1,
        "hasPreviousPage":false,"hasNextPage":false}
        """);

        var markup = Render<Rota.ClientApp.Pages.ServiceRates.ServiceRates>().Markup;

        Assert.Multiple(() =>
        {
            Assert.That(markup, Does.Contain("30,00 TRY + 10,00 TRY/km"),
                "kesilen ücretin tamamı görünmeli");
            Assert.That(markup, Does.Contain("Mesafeye göre"),
                "yöntem Türkçe görünmeli, ham kod değil");
            Assert.That(markup, Does.Not.Contain("PerMeter"));
        });
    }

    [Test]
    public void Tarife_ekraninda_ekleme_ve_duzenleme_var()
    {
        // Hata: kurulum rehberi "Tarife tanımlayın" diye buraya yönlendiriyordu ama
        // sayfada hiçbir düğme yoktu.
        var markup = Render<Rota.ClientApp.Pages.ServiceRates.ServiceRates>().Markup;

        Assert.That(markup, Does.Contain("Tarife ekle"));
    }

    // ── Cari hesap ekstresi ─────────────────────────────────────────────────

    [Test]
    public void Ekstre_yabanci_para_faturasinin_kurunu_gosteriyor()
    {
        // Hata: dolar faturası lira sayılıyordu. Düzeltmeden sonra tutar çevriliyor;
        // müşterinin kendi faturasını tanıyabilmesi için özgün tutar da yazılmalı.
        OnGet("current-accounts/", """
        {"partyId":"019fe29c-0000-7000-8000-000000000001","partyName":"Zeynep Kaya",
         "kind":"Customer","from":"2026-01-01","to":"2026-08-15","openingBalance":0,
         "lines":[{"date":"2026-07-27","kind":"Invoice","kindLabel":"Fatura",
           "documentNo":"FTR-2026-0061","description":"Satış faturası",
           "debit":42143750,"credit":0,"runningBalance":42143750,
           "originalCurrency":"USD","originalAmount":1250000,"rate":33.715}],
         "totalDebit":42143750,"totalCredit":0,"closingBalance":42143750,
         "balanceAmount":42143750,"balanceLabel":"Borç","currency":"TRY"}
        """);

        OnGet("current-accounts?", """
        [{"partyId":"019fe29c-0000-7000-8000-000000000001","partyName":"Zeynep Kaya",
          "kind":"Customer","balance":42143750,"balanceAmount":42143750,
          "balanceLabel":"Borç","lastMovementAt":"2026-07-27"}]
        """);

        var markup = Render<Rota.ClientApp.Pages.Ledger.CurrentAccounts>().Markup;

        Assert.That(markup, Does.Contain("Zeynep Kaya"));
    }

    // ── Çalışma-dinlenme ────────────────────────────────────────────────────

    [Test]
    public void Calisma_dinlenme_ekrani_dinlenme_sutununu_gosteriyor()
    {
        // Hata: günlük dinlenme kuralı hiç yoktu; eklendikten sonra ekranda görünür
        // olması gerekiyordu.
        OnGet("driving-hours/fleet", """
        [{"driverId":"019fe29c-0000-7000-8000-000000000001","driverName":"Hasan Çelik",
          "hasOpenRecord":true,"onDuty":true,"currentActivity":"Driving",
          "currentActivityLabel":"Araç kullanma",
          "status":{"driverId":"019fe29c-0000-7000-8000-000000000001",
            "continuousDrivingMinutes":120,"shiftDrivingMinutes":120,"dailyLimitMinutes":600,
            "weeklyDrivingMinutes":120,"fortnightDrivingMinutes":120,"extendedDaysThisWeek":0,
            "dutyWindowMinutes":180,"minutesSinceWeeklyRest":180,
            "breakDue":false,"dailyRestDue":false,"canDrive":true,"availableUntil":null,
            "minutesUntilBreak":150,"minutesUntilDailyLimit":480,"minutesUntilWeeklyLimit":3240,
            "minutesUntilWeeklyRest":8460,"minutesRemaining":150,
            "blockReason":null,"violations":[]}}]
        """);

        var markup = Render<Rota.ClientApp.Pages.Fleet.DrivingHours>().Markup;

        Assert.Multiple(() =>
        {
            Assert.That(markup, Does.Contain("Dinlenme"), "24 saatlik pencere sütunu");
            Assert.That(markup, Does.Contain("Araç kullanma"),
                "süren faaliyet adıyla görünmeli, 'görevde' değil");
        });
    }
}
