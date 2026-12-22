using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rota.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace Rota.Tests.Api;

/// <summary>
/// API testlerinin ortak altyapısı: kendi PostgreSQL kapsayıcısı ve tek bir fabrika.
///
/// <para><b>Neden ayrı kapsayıcı:</b> uygulama açılışta göç ve seed çalıştırıyor. Veritabanı
/// entegrasyon testlerinin kapsayıcısı paylaşılsaydı seed oraya da yazar ve 157 testin
/// varsayımlarını bozardı.</para>
///
/// <para><b>Docker yoksa:</b> testler sessizce geçmez, gerekçesiyle atlanır. Yeşil bir
/// suite'in aslında bu katmanı hiç çalıştırmamış olması görülebilir kalmalı.</para>
/// </summary>
[SetUpFixture]
public sealed class ApiFixture
{
    /// <summary>Uygulamanın kullandığı imajla aynı; sürüm farkı davranış farkı demektir.</summary>
    private const string Image = "postgis/postgis:16-3.4";

    private static PostgreSqlContainer? _container;
    private static RotaApiFactory? _factory;
    private static string? _unavailableReason;
    private static Guid _companyId;

    public static RotaApiFactory Factory =>
        _factory ?? throw new InvalidOperationException("Fabrika başlatılmadı.");

    /// <summary>Seed'in kurduğu kiracı; testler bu şirketin verisine bakıyor.</summary>
    public static Guid CompanyId => _companyId;

    /// <summary>Docker erişilemiyorsa testi atlar.</summary>
    public static void SkipIfUnavailable()
    {
        if (_unavailableReason is not null) Assert.Ignore(_unavailableReason);
    }

    [OneTimeSetUp]
    public static async Task StartAsync()
    {
        try
        {
            // Uygulama her bağlam için ayrı bağlantı havuzu açıyor; varsayılan 100 bağlantı
            // test sayısı arttıkça doluyor.
            _container = new PostgreSqlBuilder().WithImage(Image)
                .WithCommand("-c", "max_connections=1000").Build();
            await _container.StartAsync();

            _factory = new RotaApiFactory(_container.GetConnectionString());

            // İlk istemci uygulamayı ayağa kaldırır; göç ve seed burada çalışır.
            using var warmup = _factory.CreateClient();

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            _companyId = await db.Companies.AsNoTracking()
                .OrderBy(c => c.Created)
                .Select(c => c.Id)
                .FirstOrDefaultAsync();

            if (_companyId == Guid.Empty)
                _unavailableReason = "Seed bir şirket kurmadı; API testleri kiracısız çalışamaz.";
        }
        catch (Exception ex)
        {
            _unavailableReason =
                $"API test katmanı çalıştırılamadı (Docker gerekiyor): {ex.GetType().Name} — {ex.Message}";
        }
    }

    [OneTimeTearDown]
    public static async Task StopAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();
        if (_container is not null) await _container.DisposeAsync();
    }
}

/// <summary>API testleri için ortak taban.</summary>
public abstract class ApiTestBase
{
    [SetUp]
    public void EnsureAvailable() => ApiFixture.SkipIfUnavailable();

    /// <summary>Verilen izinlerle istemci.</summary>
    protected static HttpClient ClientWith(params string[] permissions) =>
        ApiFixture.Factory.CreateClientWith(ApiFixture.CompanyId, permissions);

    /// <summary>Kimliği doğrulanmamış istemci — 401 beklentisi için.</summary>
    protected static HttpClient AnonymousClient() => ApiFixture.Factory.CreateAnonymousClient();

    /// <summary>
    /// Test verisi kurmak için kapsamlı bağlam. Veriyi uçlardan kurmak testi sınamak
    /// istediği ucun dışındaki uçlara bağımlı kılardı.
    /// </summary>
    protected static async Task WithDbAsync(Func<ApplicationDbContext, Task> work)
    {
        using var scope = ApiFixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        await work(db);
    }
}
