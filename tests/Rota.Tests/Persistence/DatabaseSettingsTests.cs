using System.ComponentModel.DataAnnotations;
using Rota.Infrastructure.Configurations;

namespace Rota.Tests.Persistence;

/// <summary>
/// Veritabanı yapılandırmasının açılış doğrulaması.
///
/// <para>Bu testlerin varlık sebebi: uygulamanın bellek içi veritabanına düşme kapısı
/// kapatıldı. Artık yanlış yapılandırılmış bir sürüm sessizce çalışmaya devam edemez —
/// ama bunun yerine <b>açılışta ve anlaşılır bir mesajla</b> durması gerekir, yoksa
/// hata ilk kullanıcı isteğine kadar gizlenir.</para>
/// </summary>
[TestFixture]
public sealed class DatabaseSettingsTests
{
    private static IReadOnlyList<ValidationResult> Validate(DatabaseSettings settings)
    {
        var results = new List<ValidationResult>();

        Validator.TryValidateObject(
            settings, new ValidationContext(settings), results, validateAllProperties: true);

        return results;
    }

    [Test]
    public void Dogru_yapilandirma_gecerli()
    {
        var results = Validate(new DatabaseSettings
        {
            DBProvider = "postgresql",
            ConnectionString = "Host=localhost;Database=rota_db",
        });

        Assert.That(results, Is.Empty);
    }

    [Test]
    public void Baglanti_dizesi_yoksa_reddedilir()
    {
        var results = Validate(new DatabaseSettings { DBProvider = "postgresql" });

        Assert.That(results.Select(r => r.ErrorMessage),
            Has.Some.Contains("ConnectionString"));
    }

    [Test]
    public void Saglayici_yoksa_reddedilir()
    {
        var results = Validate(new DatabaseSettings { ConnectionString = "Host=localhost" });

        Assert.That(results.Select(r => r.ErrorMessage), Has.Some.Contains("DBProvider"));
    }

    [Test]
    public void Bilinmeyen_saglayici_acilista_reddedilir()
    {
        // Eskiden ancak DbContext ilk kez kurulurken patlıyordu; yani uygulama açılıp
        // isteği karşılarken.
        var results = Validate(new DatabaseSettings
        {
            DBProvider = "inmemory",
            ConnectionString = "Host=localhost",
        });

        Assert.That(results.Select(r => r.ErrorMessage), Has.Some.Contains("desteklenmiyor"));
    }

    [Test]
    public void Bos_yapilandirma_iki_hata_birden_verir()
    {
        // Kullanıcı eksikleri tek tek keşfetmemeli.
        Assert.That(Validate(new DatabaseSettings()), Has.Count.EqualTo(2));
    }

    [Test]
    public void Hata_mesaji_nereye_yazilacagini_soyluyor()
    {
        var message = Validate(new DatabaseSettings { DBProvider = "postgresql" })
            .Single().ErrorMessage;

        Assert.That(message, Does.Contain("DatabaseSettings__ConnectionString"),
            "ortam değişkeni adı mesajda geçmeli; dağıtımı yapan kişi kodu okumak zorunda kalmasın");
    }

    [Test]
    public void Sadece_bosluk_iceren_deger_dolu_sayilmaz()
    {
        var results = Validate(new DatabaseSettings
        {
            DBProvider = "postgresql",
            ConnectionString = "   ",
        });

        Assert.That(results, Is.Not.Empty);
    }
}
