using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Compliance;

namespace Rota.Tests.Compliance;

/// <summary>
/// VKN → unvan çözümü.
///
/// <para><b>Bu testlerin asıl konusu dayanıklılık.</b> Sorgunun kendisi bir kolaylık;
/// asıl kural, kayıt akışının ondan hiçbir şekilde etkilenmemesi. Dış servis yavaşlarsa,
/// kapanırsa, çöp döndürürse ya da şemasını değiştirirse sonuç hep aynı olmalı:
/// "çözülemedi" ve kullanıcı unvanı elle yazar. Fırlatılan tek bir istisna, kolaylık
/// olsun diye eklenen bu özelliği ürünün önündeki en büyük engele çevirirdi.</para>
/// </summary>
[TestFixture]
public sealed class VknLookupTests
{
    private const string ValidVkn = "4540536920";

    private static GibVknLookup Build(HttpMessageHandler handler, VknLookupSettings? settings = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://ivd.example") },
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(settings ?? new VknLookupSettings
            {
                Enabled = true,
                SessionKey = "anahtar",
                UserId = "kullanici",
                TimeoutSeconds = 2,
            }),
            NullLogger<GibVknLookup>.Instance);

    [Test]
    public async Task Saglayici_bagli_degilse_cozulemedi_donuyor()
    {
        var lookup = new DisabledVknLookup();

        var result = await lookup.LookupAsync(ValidVkn);

        Assert.Multiple(() =>
        {
            Assert.That(lookup.IsLive, Is.False);
            Assert.That(result.Resolved, Is.False);
            // Sahte unvan üretmiyor: yanlış unvan faturaya birebir geçer.
            Assert.That(result.Title, Is.Null);
        });
    }

    [Test]
    public async Task Anahtar_yoksa_devreye_girmiyor()
    {
        // Enabled true ama anahtar boş: dışarı istek atmanın anlamı yok, uç zaten
        // anahtarsız isteği reddediyor.
        var lookup = Build(new ThrowingHandler(), new VknLookupSettings { Enabled = true });

        var result = await lookup.LookupAsync(ValidVkn);

        Assert.Multiple(() =>
        {
            Assert.That(lookup.IsLive, Is.False);
            Assert.That(result.Resolved, Is.False);
        });
    }

    [Test]
    public async Task Gecersiz_vkn_disari_sorulmuyor()
    {
        var handler = new ThrowingHandler();
        var lookup = Build(handler);

        var result = await lookup.LookupAsync("1111111111");

        Assert.Multiple(() =>
        {
            Assert.That(result.Resolved, Is.False);
            Assert.That(handler.CallCount, Is.Zero, "geçersiz VKN için dış istek atıldı");
        });
    }

    [Test]
    public async Task Unvan_cozulebiliyor()
    {
        var lookup = Build(new ScriptedHandler(
            login: """{"token":"abc"}""",
            dispatch: """{"error":"0","data":{"unvan":"Rota Lojistik A.Ş.","vergiDairesi":"Kadıköy"}}"""));

        var result = await lookup.LookupAsync(ValidVkn);

        Assert.Multiple(() =>
        {
            Assert.That(result.Resolved, Is.True);
            Assert.That(result.Title, Is.EqualTo("Rota Lojistik A.Ş."));
            Assert.That(result.TaxOffice, Is.EqualTo("Kadıköy"));
        });
    }

    [Test]
    public async Task Servis_hata_verirse_cozulemedi_donuyor()
    {
        // Ağ hatası yukarı taşınmamalı: çağıran taraf try/catch yazmak zorunda kalmasın.
        var result = await Build(new ThrowingHandler(alwaysThrow: true)).LookupAsync(ValidVkn);

        Assert.Multiple(() =>
        {
            Assert.That(result.Resolved, Is.False);
            Assert.That(result.Reason, Is.EqualTo("servise ulaşılamadı"));
        });
    }

    [Test]
    public async Task Yanit_beklenmedik_semadaysa_cozulemedi_donuyor()
    {
        // Belgelenmemiş bir uçla çalışıyoruz; alan adları habersiz değişebilir.
        // Şema değişikliği kayıt akışını kırmamalı, yalnızca kolaylığı devre dışı bırakmalı.
        var lookup = Build(new ScriptedHandler(
            login: """{"token":"abc"}""",
            dispatch: """{"error":"0","data":{"bambaska":"alan"}}"""));

        var result = await lookup.LookupAsync(ValidVkn);

        Assert.Multiple(() =>
        {
            Assert.That(result.Resolved, Is.False);
            Assert.That(result.Reason, Is.EqualTo("yanıtta unvan yok"));
        });
    }

    [Test]
    public async Task Oturum_acilamazsa_cozulemedi_donuyor()
    {
        var lookup = Build(new ScriptedHandler(
            login: """{"error":"1","messages":[{"text":"Predefined sessionId does not match"}]}""",
            dispatch: """{"error":"0","data":{"unvan":"Görünmemeli"}}"""));

        var result = await lookup.LookupAsync(ValidVkn);

        Assert.Multiple(() =>
        {
            Assert.That(result.Resolved, Is.False);
            Assert.That(result.Reason, Is.EqualTo("oturum açılamadı"));
        });
    }

    [Test]
    public async Task Zaman_asimi_kullaniciyi_bekletmiyor()
    {
        var settings = new VknLookupSettings
        {
            Enabled = true, SessionKey = "a", UserId = "b", TimeoutSeconds = 1,
        };
        var lookup = Build(new SlowHandler(TimeSpan.FromSeconds(30)), settings);

        var started = Environment.TickCount64;
        var result = await lookup.LookupAsync(ValidVkn);
        var elapsed = Environment.TickCount64 - started;

        Assert.Multiple(() =>
        {
            Assert.That(result.Resolved, Is.False);
            Assert.That(result.Reason, Is.EqualTo("zaman aşımı"));
            // Ayarlanan süreye uyuyor: kayıt formu 30 saniye kilitlenmemeli.
            Assert.That(elapsed, Is.LessThan(10_000), "zaman aşımı ayarına uyulmadı");
        });
    }

    [Test]
    public async Task Ayni_vkn_ikinci_kez_disari_sorulmuyor()
    {
        // Unvan sık değişen bir veri değil; her tuşta yeniden sormak hem sağlayıcıyı
        // gereksiz yorar hem de hız sınırına takılmanın en kısa yolu.
        var handler = new ScriptedHandler(
            login: """{"token":"abc"}""",
            dispatch: """{"error":"0","data":{"unvan":"Rota Lojistik A.Ş."}}""");
        var lookup = Build(handler);

        await lookup.LookupAsync(ValidVkn);
        var callsAfterFirst = handler.CallCount;
        var second = await lookup.LookupAsync(ValidVkn);

        Assert.Multiple(() =>
        {
            Assert.That(second.Resolved, Is.True);
            Assert.That(handler.CallCount, Is.EqualTo(callsAfterFirst), "ikinci sorgu önbelleğe düşmedi");
        });
    }

    // ── Sahte HTTP katmanı ────────────────────────────────────────────────

    private sealed class ThrowingHandler(bool alwaysThrow = false) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            CallCount++;

            if (alwaysThrow) throw new HttpRequestException("ağ yok");

            throw new InvalidOperationException("bu senaryoda dış istek atılmamalıydı");
        }
    }

    private sealed class ScriptedHandler(string login, string dispatch) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            CallCount++;

            var body = request.RequestUri!.AbsolutePath.Contains("assos-login") ? login : dispatch;

            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class SlowHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(delay, ct);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        }
    }
}
