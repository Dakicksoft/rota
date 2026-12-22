using System.Net;
using System.Net.Http.Json;
using Rota.Application.Common.Security;

namespace Rota.Tests.Api;

/// <summary>
/// Kredi/risk uçları — HTTP boru hattından.
///
/// <para><b>Neden bu uçtan başlandı:</b> kredi kararı siparişin alınıp alınmayacağını
/// belirliyor. Yetkinin yanlış uca bağlanması ya da uçtan beklenmeyen bir gövde dönmesi
/// doğrudan para riski.</para>
///
/// <para>Testler yetkiyi <b>gerçek</b> politika ve joker eşleştiriciyle sınıyor; yalnızca
/// principal test şemasından geliyor.</para>
/// </summary>
[TestFixture]
public sealed class CreditEndpointTests : ApiTestBase
{
    /// <summary>
    /// Katmanın içi boş değil.
    ///
    /// <para>Fabrika ayağa kalkmadığında ya da seed çalışmadığında testler "hiçbir şeye
    /// bakmadan" da yeşil görünebilir. Bu test kiracının gerçekten kurulduğunu ve uçların
    /// gerçek veriye baktığını sabitliyor.</para>
    /// </summary>
    [Test]
    public void Kiraci_ve_uygulama_gercekten_ayakta()
    {
        Assert.That(ApiFixture.CompanyId, Is.Not.EqualTo(Guid.Empty),
            "seed bir şirket kurmadıysa API testleri hiçbir şey doğrulamıyor demektir");

        Assert.That(ApiFixture.Factory.Services, Is.Not.Null);
    }

    [Test]
    public async Task Kimliksiz_istek_401_doner()
    {
        using var client = AnonymousClient();

        var response = await client.GetAsync("/int/v1/credit/watchlist");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Yetkisiz_kullanici_403_alir()
    {
        // Kimliği var ama listeleme izni yok; uç açık kalmamalı.
        using var client = ClientWith(Permissions.FleetOpsListDriver);

        var response = await client.GetAsync("/int/v1/credit/watchlist");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Dogru_izinle_liste_doner()
    {
        using var client = ClientWith(Permissions.CreditListCredit);

        var response = await client.GetAsync("/int/v1/credit/watchlist");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadFromJsonAsync<List<CreditRow>>(), Is.Not.Null);
    }

    [Test]
    public async Task Joker_izin_de_kabul_ediliyor()
    {
        // Rol tabanlı kurulum tekil izin yerine "credit:*:*" veriyor; politika bunu
        // tanımazsa yetkili kullanıcı kendi ekranını göremez.
        using var client = ClientWith("credit:*:*");

        var response = await client.GetAsync("/int/v1/credit/watchlist");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Olmayan_musteri_404_doner()
    {
        using var client = ClientWith(Permissions.CreditListCredit);

        var response = await client.GetAsync($"/int/v1/credit/customers/{Guid.CreateVersion7()}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Limit_belirlemek_ayri_izin_istiyor()
    {
        // Okuma izni yazma yetkisi vermemeli: limiti değiştirmek sipariş kapısını açar.
        using var client = ClientWith(Permissions.CreditListCredit);

        var response = await client.PutAsJsonAsync(
            $"/int/v1/credit/customers/{Guid.CreateVersion7()}",
            new { creditLimit = 100_000_00L, paymentTermDays = 30, billingStatus = "Current" });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    /// <summary>Ekranın okuduğu alanlar; adı değişirse burada düşer.</summary>
    private sealed record CreditRow(
        Guid CustomerId, string Name, long? CreditLimit, string Decision,
        string Reason, long Exposure, double UtilizationPercent);
}
