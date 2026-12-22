using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Infrastructure.Ledger;

namespace Rota.Tests.Ledger;

/// <summary>
/// Kur tablosunun davranışı. Kritik kural: hafta sonunda bülten yoktur ve o gün kesilen
/// bir belge kur bulamadığı için işlemi durdurmamalıdır.
/// </summary>
[TestFixture]
public sealed class ExchangeRateServiceTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 10, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => ExchangeRateServiceTests.Now;
    }

    /// <summary>Ağ yerine sabit yanıt döndürür — test TCMB'ye çıkmaz.</summary>
    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<string> Requested { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested.Add(request.RequestUri!.ToString());

            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body),
            });
        }
    }

    private TestApplicationDbContext _db = null!;

    [SetUp]
    public void SetUp() => _db = TestApplicationDbContext.CreateInMemory();

    [TearDown]
    public void TearDown() => _db.Dispose();

    private ExchangeRateService Service(HttpMessageHandler? handler = null) =>
        new(_db, new HttpClient(handler ?? new StubHandler(HttpStatusCode.NotFound, "")),
            new FixedClock(), NullLogger<ExchangeRateService>.Instance);

    private async Task SeedAsync(string currency, DateOnly date, decimal buying)
    {
        _db.ExchangeRates.Add(ExchangeRate.Create(currency, date, buying, buying + 0.05m));
        await _db.SaveChangesAsync();
    }

    [Test]
    public async Task Yerel_para_icin_kur_bire_esittir()
    {
        Assert.That(await Service().GetRateAsync("TRY", new DateOnly(2026, 5, 20)), Is.EqualTo(1m));
        Assert.That(await Service().GetRateAsync(null, new DateOnly(2026, 5, 20)), Is.EqualTo(1m));
    }

    [Test]
    public async Task Gunun_kuru_varsa_o_kullanilir()
    {
        await SeedAsync("USD", new DateOnly(2026, 5, 20), 34.1234m);

        Assert.That(await Service().GetRateAsync("USD", new DateOnly(2026, 5, 20)), Is.EqualTo(34.1234m));
    }

    [Test]
    public async Task Hafta_sonunda_son_yayimlanan_bultene_dusulur()
    {
        // 22.05.2026 cuma, 24.05.2026 pazar. Pazar günü bülten yoktur.
        await SeedAsync("USD", new DateOnly(2026, 5, 22), 34.5m);

        var rate = await Service().GetRateAsync("USD", new DateOnly(2026, 5, 24));

        Assert.That(rate, Is.EqualTo(34.5m));
    }

    [Test]
    public async Task Gelecek_tarihli_kur_kullanilmaz()
    {
        // Sonraki günün bülteni bugünkü kaydı değerlemez.
        await SeedAsync("USD", new DateOnly(2026, 5, 25), 35m);

        Assert.That(await Service().GetRateAsync("USD", new DateOnly(2026, 5, 20)), Is.Null);
    }

    [Test]
    public async Task Cok_eski_kur_kabul_edilmez()
    {
        await SeedAsync("USD", new DateOnly(2026, 4, 1), 33m);

        Assert.That(await Service().GetRateAsync("USD", new DateOnly(2026, 5, 20)), Is.Null,
            "50 gün önceki kurla değerleme yapılmamalı");
    }

    [Test]
    public async Task Kur_yoksa_null_doner()
    {
        Assert.That(await Service().GetRateAsync("EUR", new DateOnly(2026, 5, 20)), Is.Null);
    }

    [Test]
    public async Task Elle_girilen_kur_ayni_gunun_kaydini_gunceller()
    {
        var service = Service();
        var date = new DateOnly(2026, 5, 20);

        await service.UpsertAsync("USD", date, 34m);
        await service.UpsertAsync("USD", date, 35m);

        var records = await _db.ExchangeRates.Where(r => r.Currency == "USD").ToListAsync();

        Assert.That(records, Has.Count.EqualTo(1), "aynı gün için ikinci satır açılmamalı");
        Assert.Multiple(() =>
        {
            Assert.That(records[0].ForexBuying, Is.EqualTo(35m));
            Assert.That(records[0].Source, Is.EqualTo(ExchangeRate.SourceManual));
        });
    }

    [Test]
    public async Task Tcmb_bulteni_kaydedilir()
    {
        const string xml = """
            <Tarih_Date Tarih="20.05.2026" Bulten_No="2026/95">
              <Currency CurrencyCode="USD"><Unit>1</Unit><ForexBuying>34.1234</ForexBuying>
                <ForexSelling>34.1845</ForexSelling></Currency>
              <Currency CurrencyCode="EUR"><Unit>1</Unit><ForexBuying>37.5000</ForexBuying>
                <ForexSelling>37.6000</ForexSelling></Currency>
            </Tarih_Date>
            """;

        var result = await Service(new StubHandler(HttpStatusCode.OK, xml)).SyncFromTcmbAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(result.Imported, Is.EqualTo(2));
            Assert.That(result.RateDate, Is.EqualTo(new DateOnly(2026, 5, 20)));
        });

        Assert.That(await _db.ExchangeRates.CountAsync(), Is.EqualTo(2));
    }

    [Test]
    public async Task Ayni_bulten_iki_kez_cekilirse_satir_cogalmaz()
    {
        const string xml = """
            <Tarih_Date Tarih="20.05.2026">
              <Currency CurrencyCode="USD"><Unit>1</Unit><ForexBuying>34.1234</ForexBuying></Currency>
            </Tarih_Date>
            """;

        var service = Service(new StubHandler(HttpStatusCode.OK, xml));
        await service.SyncFromTcmbAsync();
        var second = await service.SyncFromTcmbAsync();

        Assert.Multiple(() =>
        {
            Assert.That(second.Imported, Is.Zero);
            Assert.That(second.Updated, Is.EqualTo(1));
        });

        Assert.That(await _db.ExchangeRates.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task Bulten_bulunamazsa_geriye_gidilir_sonra_pes_edilir()
    {
        var handler = new StubHandler(HttpStatusCode.NotFound, "");

        var result = await Service(handler).SyncFromTcmbAsync(new DateOnly(2026, 5, 20));

        Assert.That(result.Success, Is.False);
        Assert.That(handler.Requested, Has.Count.EqualTo(6), "istenen gün + beş gün geri");
    }

    [Test]
    public async Task Aralik_sorgusu_yeniden_eskiye_siralanir()
    {
        await SeedAsync("USD", new DateOnly(2026, 5, 18), 34m);
        await SeedAsync("USD", new DateOnly(2026, 5, 20), 34.5m);

        var list = await Service().ListAsync(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31));

        Assert.That(list[0].RateDate, Is.EqualTo(new DateOnly(2026, 5, 20)));
    }
}
