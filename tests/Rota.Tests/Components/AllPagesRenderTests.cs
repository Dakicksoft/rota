using System.Reflection;
using System.Text;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace Rota.Tests.Components;

/// <summary>
/// Bütün ekranların render taraması.
///
/// <para><b>Neden tek tek değil tarama:</b> 101 sayfa var ve sayı artıyor. Tek tek yazılan
/// testler yeni eklenen sayfayı kapsamaz. Tarama listeyi yönlendirme özniteliklerinden
/// okuyor — yarın eklenen sayfa da otomatik denetleniyor.</para>
///
/// <para><b>Ne sınıyor:</b> her ekran <b>veri yokken</b> hatasız açılmalı. Yeni kurulan bir
/// kiracıda bütün listeler boştur; boş koleksiyonda patlayan ekran, ürünü ilk açan
/// müşterinin gördüğü ilk şeydir. Bu, derinlemesine davranış testi değil — dumanı görme
/// testi; ama tek satır kodla 101 ekranı birden kapsıyor.</para>
/// </summary>
[TestFixture]
public sealed class AllPagesRenderTests : ComponentTestBase
{
    /// <summary>
    /// Taramadan çıkarılan sayfalar — her biri gerekçesiyle. Buraya bir şey eklemek
    /// bilinçli bir karar olmalı.
    /// </summary>
    private static readonly Dictionary<string, string> Excluded = new()
    {
        // WASM uzak kimlik doğrulama altyapısını (IRemoteAuthenticationService) istiyor;
        // taklidi tarayıcı dışında anlam taşımıyor, kendi akışı E2E'de sınanmalı.
        ["Rota.ClientApp.Pages.Authentication"] = "WASM uzak kimlik doğrulama kabuğu",
    };

    /// <summary>
    /// Tekil nesne dönen özet uçları.
    ///
    /// <para>Varsayılan sahte cevap boş dizi; bu uçlar liste değil özet döndürüyor. Boş
    /// nesne (<c>{}</c>) de yetmiyor: DTO'ların koleksiyon alanları <c>null</c> kalıyor ve
    /// sayfa haklı olarak patlıyor. <b>Gerçek API boş kiracıda bile diziyi boş gönderir,
    /// null göndermez</b> — bu yüzden sahte cevap da sıfırlar ve boş dizilerle kuruluyor.
    /// Aksi hâlde test, üretimde olmayan bir durumu hata diye raporlardı.</para>
    /// </summary>
    private static readonly (string Path, string Body)[] ObjectEndpoints =
    [
        ("/contracts/overview", """{"activeCount":0,"expiringCount":0,"noticeDuePastCount":0,"draftCount":0,"alerts":[]}"""),
        ("/expenses/summary", """{"pendingTotal":0,"pendingCount":0,"approvedUnpaid":0,"monthTotal":0,"openAdvances":0,"openAdvanceCount":0,"byCategory":[]}"""),
        ("/compliance/fleet", """{"readyVehicles":0,"blockedVehicles":0,"readyDrivers":0,"blockedDrivers":0,"expiredCount":0,"expiringCount":0,"expiring":[]}"""),
        ("/hr/overview", """{"activeCount":0,"pendingLeaveCount":0,"onLeaveToday":0,"monthlyPayrollCost":0,"balances":[]}"""),
        ("/payroll/parameters", """{"year":2026,"minimumWageGross":0,"sgkEmployeeRate":0,"unemploymentEmployeeRate":0,"sgkEmployerRate":0,"unemploymentEmployerRate":0,"stampDutyRate":0,"sgkCeilingMultiplier":0,"sgkCeiling":0,"applyMinimumWageExemption":false,"taxBrackets":[]}"""),

        // Envanter özeti kök yolda; sorgu parametresi ayırt edici.
        ("reorderOnly", """{"itemCount":0,"warehouseCount":0,"totalValue":0,"reorderCount":0,"items":[]}"""),

        ("/ledger/assets/", """{"totalCost":0,"totalAccumulated":0,"totalBookValue":0,"activeCount":0,"fullyDepreciatedCount":0,"monthlyDepreciation":0,"assets":[]}"""),
    ];

    private static IReadOnlyList<Type> PageTypes() =>
        typeof(Rota.ClientApp.Services.ApiLinkService).Assembly
            .GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false }
                        && typeof(IComponent).IsAssignableFrom(t)
                        && t.GetCustomAttribute<RouteAttribute>() is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();

    [Test]
    public void Her_ekran_bos_veriyle_hatasiz_aciliyor()
    {
        foreach (var (path, body) in ObjectEndpoints) OnGet(path, body);

        var failures = new StringBuilder();
        var rendered = 0;

        foreach (var page in PageTypes())
        {
            var name = page.FullName ?? page.Name;
            if (Excluded.ContainsKey(name)) continue;

            try
            {
                // Yol parametreleri verilmiyor: sayfa parametresiz de açılabilmeli.
                // "Kimlik gelmediğinde ne oluyor" gerçek bir durum — derin bağlantı,
                // yenileme, geçersiz kimlik hepsi buraya düşüyor.
                Render(builder =>
                {
                    builder.OpenComponent(0, page);
                    builder.CloseComponent();
                });

                rendered++;
            }
            catch (Exception ex)
            {
                // İç istisna asıl nedeni taşıyor; dış sarmalayıcı hep aynı.
                var reason = (ex.InnerException ?? ex).Message.Split('\n')[0];
                failures.AppendLine($"  {name}\n      {reason}");
            }
        }

        NUnit.Framework.TestContext.Out.WriteLine(
            $"Render edilen ekran: {rendered} / {PageTypes().Count}");

        Assert.That(failures.ToString(), Is.Empty,
            $"boş veriyle açılmayan ekranlar:\n{failures}");
    }

    [Test]
    public void Taranan_ekran_sayisi_beklenen_buyuklukte()
    {
        // Tarama yanlışlıkla boş kalırsa yukarıdaki test sessizce geçer.
        Assert.That(PageTypes(), Has.Count.GreaterThan(80),
            "sayfa listesi okunamadıysa tarama boşa çalışır");
    }
}
