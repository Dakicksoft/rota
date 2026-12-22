using System.Text.Json;
using Rota.Application.Features.ServiceRates;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Tests.ClientApp;

/// <summary>
/// Ücret yönteminin Türkçe karşılığı.
///
/// <para><b>Bulunan hata:</b> <see cref="RateCalculationMethod"/> için hiçbir yerde karşılık
/// yazılmamıştı; DTO enum'u <c>ToString()</c> ile taşıdığı için ekranda "PerMeter",
/// "FixedRate" gibi ham kodlar görünüyordu — uygulamanın geri kalanı Türkçeleştirilmişken
/// burası atlanmıştı.</para>
/// </summary>
[TestFixture]
public sealed class ServiceRateLabelTests
{
    private static ServiceRateDto Dto(string method) => new(
        Guid.NewGuid(), "rate_x", "Test", "delivery", method,
        3_000, null, null, "TRY", false, false, null, null, null);

    [Test]
    public void Butun_yontemlerin_karsiligi_var()
    {
        // Bir yöntem eklenip karşılığı yazılmazsa ekranda ham kod görünür; kullanıcı
        // "Parcel" yazan bir tarifeye bakıp ne olduğunu anlayamaz.
        Assert.Multiple(() =>
        {
            foreach (var method in Enum.GetValues<RateCalculationMethod>())
                Assert.That(ServiceRate.Label(method), Is.Not.EqualTo(method.ToString()),
                    $"{method} için Türkçe karşılık yazılmamış");
        });
    }

    [TestCase(RateCalculationMethod.FixedRate, "Sabit ücret")]
    [TestCase(RateCalculationMethod.PerMeter, "Mesafeye göre")]
    [TestCase(RateCalculationMethod.PerDrop, "Durağa göre")]
    public void Diyalogdaki_etiketlerle_ayni(RateCalculationMethod method, string expected)
    {
        // ServiceRateDialog istemci tarafında aynı metinleri tekrarlıyor (istemci domaine
        // başvurmuyor). Ayrışırlarsa aynı yöntem iki ekranda iki ad taşır.
        Assert.That(ServiceRate.Label(method), Is.EqualTo(expected));
    }

    [Test]
    public void Etiket_json_ciktisina_giriyor()
    {
        // Hesaplanan özellik; serileştirme onu atlarsa ekran yine ham kod gösterirdi.
        var json = JsonSerializer.Serialize(Dto("PerMeter"), new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });

        Assert.That(json, Does.Contain("\"methodLabel\""));
        Assert.That(JsonDocument.Parse(json).RootElement
            .GetProperty("methodLabel").GetString(), Is.EqualTo("Mesafeye göre"));
    }

    [Test]
    public void Taninmayan_yontem_oldugu_gibi_kaliyor()
    {
        // Uydurma bir çeviri, yanlış bir çeviridir; kod olduğu gibi görünsün ki
        // eksikliği fark edilsin.
        Assert.That(Dto("SonradanEklenen").MethodLabel, Is.EqualTo("SonradanEklenen"));
    }
}
