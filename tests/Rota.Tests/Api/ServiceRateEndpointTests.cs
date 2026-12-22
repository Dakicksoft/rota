using System.Net;
using System.Net.Http.Json;
using Rota.Application.Common.Security;

namespace Rota.Tests.Api;

/// <summary>
/// Tarife uçları — HTTP boru hattından.
///
/// <para><b>Neden burası:</b> güncelleme ucu, kademe desteği ve COD/yoğun saat ayarları bu
/// oturumda eklendi; hepsi yalnızca elle denendi. Kademelerin "toptan değişim" semantiği
/// özellikle riskli: yanlış kurulursa ekranda silinen kademe veritabanında kalır.</para>
/// </summary>
[TestFixture]
public sealed class ServiceRateEndpointTests : ApiTestBase
{
    private static async Task<Guid> CreateRateAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/int/v1/service-rates", body);
        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<CreatedResponse>())!.Id;
    }

    [Test]
    public async Task Olusturma_ayri_izin_istiyor()
    {
        using var client = ClientWith(Permissions.FleetOpsListServiceRate);

        var response = await client.PostAsJsonAsync("/int/v1/service-rates",
            new { serviceName = "Test", method = "FixedRate", baseFee = 100_00L });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Guncelleme_kimligi_koruyor()
    {
        // Güncelleme ucu olmadan fiyat değiştirmenin tek yolu silip yeniden yaratmaktı;
        // o da kimliği ve genel kodu değiştiriyordu.
        using var client = ClientWith(
            Permissions.FleetOpsCreateServiceRate, Permissions.FleetOpsUpdateServiceRate,
            Permissions.FleetOpsListServiceRate);

        var id = await CreateRateAsync(client, new
        {
            serviceName = "Şehir İçi", method = "PerMeter",
            baseFee = 30_00L, perUnitFee = 10_00L, perUnitType = "km",
        });

        var updated = await client.PutAsJsonAsync($"/int/v1/service-rates/{id}", new
        {
            serviceName = "Şehir İçi", method = "PerMeter",
            baseFee = 30_00L, perUnitFee = 25_00L, perUnitType = "km",
        });

        Assert.That(updated.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var rates = await client.GetFromJsonAsync<Paged<RateRow>>(
            "/int/v1/service-rates?page=1&pageSize=50");

        var rate = rates!.Items.Single(r => r.Id == id);

        Assert.Multiple(() =>
        {
            Assert.That(rate.PerUnitFee, Is.EqualTo(25_00L), "yeni fiyat");
            Assert.That(rate.MethodLabel, Is.EqualTo("Mesafeye göre"), "etiket Türkçe gelmeli");
        });
    }

    [Test]
    public async Task Olmayan_tarife_guncellenemez()
    {
        using var client = ClientWith(Permissions.FleetOpsUpdateServiceRate);

        var response = await client.PutAsJsonAsync(
            $"/int/v1/service-rates/{Guid.CreateVersion7()}",
            new { serviceName = "Yok", method = "FixedRate", baseFee = 100_00L });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Kademeler_toptan_degisiyor()
    {
        // Satır satır eşleştirme yapılsaydı ekranda silinen kademe veritabanında kalırdı.
        using var client = ClientWith(
            Permissions.FleetOpsCreateServiceRate, Permissions.FleetOpsUpdateServiceRate,
            Permissions.FleetOpsViewServiceRate);

        var id = await CreateRateAsync(client, new
        {
            serviceName = "Kademeli", method = "MultiZoneDistance",
            baseFee = 50_00L, perUnitType = "km",
            fees = new[]
            {
                new { fee = 20_00L, min = (double?)0, max = (double?)10, priority = 0, isFallback = false },
                new { fee = 45_00L, min = (double?)10.01, max = (double?)50, priority = 0, isFallback = false },
                new { fee = 90_00L, min = (double?)null, max = (double?)null, priority = 0, isFallback = true },
            },
        });

        var before = await client.GetFromJsonAsync<RateDetail>($"/int/v1/service-rates/{id}");
        Assert.That(before!.Fees, Has.Count.EqualTo(3));

        await client.PutAsJsonAsync($"/int/v1/service-rates/{id}", new
        {
            serviceName = "Kademeli", method = "MultiZoneDistance",
            baseFee = 50_00L, perUnitType = "km",
            fees = new[]
            {
                new { fee = 35_00L, min = 0d, max = 10d, priority = 0, isFallback = false },
            },
        });

        var after = await client.GetFromJsonAsync<RateDetail>($"/int/v1/service-rates/{id}");

        Assert.Multiple(() =>
        {
            Assert.That(after!.Fees, Has.Count.EqualTo(1), "eski kademeler silinmeli");
            Assert.That(after.Fees[0].Fee, Is.EqualTo(35_00L));
        });
    }

    [Test]
    public async Task Ters_aralikli_kademe_reddediliyor()
    {
        // Alt sınırı üst sınırından büyük kademe hiçbir mesafeye uymaz: tanımlanmış
        // görünür ama fiyat sessizce taban ücrete düşer.
        using var client = ClientWith(
            Permissions.FleetOpsCreateServiceRate, Permissions.FleetOpsUpdateServiceRate);

        var id = await CreateRateAsync(client, new
        {
            serviceName = "Kademeli", method = "MultiZoneDistance", baseFee = 50_00L,
        });

        var response = await client.PutAsJsonAsync($"/int/v1/service-rates/{id}", new
        {
            serviceName = "Kademeli", method = "MultiZoneDistance", baseFee = 50_00L,
            fees = new[]
            {
                new { fee = 20_00L, min = 50d, max = 10d, priority = 0, isFallback = false },
            },
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest)
            .Or.EqualTo(HttpStatusCode.UnprocessableEntity));
    }

    [Test]
    public async Task Cod_kapatilabiliyor()
    {
        // Açma yolu vardı, kapatma yolu yoktu; gövdede cod verilmezse kaldırılmalı.
        using var client = ClientWith(
            Permissions.FleetOpsCreateServiceRate, Permissions.FleetOpsUpdateServiceRate,
            Permissions.FleetOpsListServiceRate);

        var id = await CreateRateAsync(client, new
        {
            serviceName = "COD'lu", method = "FixedRate", baseFee = 100_00L,
            cod = new { calculationMethod = "percent", flatFee = (long?)null, percent = 2d },
        });

        await client.PutAsJsonAsync($"/int/v1/service-rates/{id}",
            new { serviceName = "COD'lu", method = "FixedRate", baseFee = 100_00L });

        var rates = await client.GetFromJsonAsync<Paged<RateRow>>(
            "/int/v1/service-rates?page=1&pageSize=50");

        Assert.That(rates!.Items.Single(r => r.Id == id).HasCodFee, Is.False);
    }

    private sealed record CreatedResponse(Guid Id);
    private sealed record Paged<T>(List<T> Items);
    private sealed record RateRow(
        Guid Id, string ServiceName, string RateCalculationMethod, string MethodLabel,
        long? BaseFee, long? PerUnitFee, bool HasCodFee);
    private sealed record RateDetail(RateRow Rate, List<FeeRow> Fees);
    private sealed record FeeRow(Guid Id, long Fee, double? Min, double? Max, bool IsFallback);
}
