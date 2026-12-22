using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using EntityFramework.Exceptions.PostgreSQL;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Rota.Application.Common.Services;
using Rota.Infrastructure.Persistence;
using Rota.Infrastructure.Persistence.Interceptors;
using Rota.Infrastructure.Persistence.Seed;
using Rota.Infrastructure.Services;
using Testcontainers.PostgreSql;

namespace Rota.Tests.Database;

/// <summary>
/// Gerçek PostgreSQL'e karşı ikinci test katmanı.
///
/// <para><b>Neden gerekli:</b> testlerin tamamı bellek içi sağlayıcıdaydı. Bellek içi
/// sağlayıcı tekil indeksleri uygulamaz ve işlemleri yok sayar — dolayısıyla 121 tekil
/// kısıt, <c>UniqueConstraintException → 400</c> sözleşmesi ve geri alma davranışının
/// tamamı hiç tetiklenemiyordu. "Testler geçiyor" ile "veritabanı bunu gerçekten
/// engelliyor" arasındaki fark tam olarak buradaydı.</para>
///
/// <para><b>PostGIS imajı:</b> model geometri sütunları içeriyor; düz <c>postgres</c>
/// imajında göç <c>type geometry does not exist</c> ile düşer.</para>
///
/// <para><b>Docker yoksa:</b> testler sessizce geçmez, <c>Ignore</c> ile atlanır ve
/// nedeni yazar. Yeşil bir suite'in aslında bu katmanı hiç çalıştırmamış olması
/// görülebilir kalmalı.</para>
/// </summary>
/// <summary>
/// Npgsql'in eski (legacy) timestamp davranışı.
///
/// <para><b>Neden modül başlatıcı:</b> bu anahtar Npgsql'in tip eşlemesi ilk kez
/// kurulurken okunuyor ve bir daha bakılmıyor. Bir test metodunun içinden set etmek
/// geç kalıyor — ölçüldü, eşleme çoktan kurulmuş oluyor. Modül başlatıcı derleme
/// yüklenirken çalıştığı için tek güvenilir yer burası.</para>
///
/// <para><b>Neden gerekli:</b> üretim bu anahtarı
/// <c>DependencyInjection.CreateNpgsqlDataSource</c> içinde, model kurulmadan önce açıyor.
/// Test altyapısı kendi seçeneklerini kurduğu için o yolu hiç geçmiyordu ve anahtar
/// kapalı kalıyordu. Sonuç, testlerin üretimden farklı bir modele bakması oluyordu:
/// anahtar kapalıyken Npgsql <c>DateTime</c>'ı <c>timestamptz</c>'ye eşliyor, oysa
/// şemadaki 443 sütun <c>timestamp without time zone</c>. Veritabanından
/// <c>Kind=Unspecified</c> gelen değer geri yazılamayıp testler üretimde olmayan bir
/// hatayla düşüyordu.</para>
///
/// <para>Anahtarın kendisi kalıcı bir çözüm değil — Npgsql onu eski kod için geçici
/// tutuyor. Bırakılacaksa şemanın timestamptz'ye taşınması gerekir; ama o ayrı ve
/// veri dönüşümü içeren bir iş. Buradaki amaç testin üretimi taklit etmesi.</para>
/// </summary>
internal static class NpgsqlLegacyTimestampSwitch
{
    [ModuleInitializer]
    internal static void Enable() =>
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
}

[SetUpFixture]
public sealed class PostgresFixture
{
    /// <summary>Uygulamanın kullandığı imajla aynı; sürüm farkı davranış farkı demektir.</summary>
    private const string Image = "postgis/postgis:16-3.4";

    private static PostgreSqlContainer? _container;

    /// <summary>Docker erişilemediğinde atlama gerekçesi; null ise katman çalışabilir.</summary>
    private static string? _unavailableReason;

    /// <summary>Model kurulumunun ihtiyaç duyduğu asgari hizmetler.</summary>
    private static ServiceProvider? _modelServices;

    /// <summary>
    /// Tek veri kaynağı, tek havuz. Bağlam başına yeni <c>NpgsqlDataSource</c> kurmak her
    /// birine ayrı havuz açar; eşzamanlı testlerde sunucu "too many clients" ile düşer.
    /// </summary>
    private static NpgsqlDataSource? _dataSource;

    /// <summary>Bağlantı dizesi — göçler uygulanmış, boş bir veritabanı.</summary>
    public static string ConnectionString =>
        _container?.GetConnectionString()
        ?? throw new InvalidOperationException("Kapsayıcı başlatılmadı.");

    [OneTimeSetUp]
    public static async Task StartAsync()
    {
        _modelServices = new ServiceCollection()
            .AddLogging()
            // Identity'nin model şekli çalışma zamanı ayarına bağlı: Version3 passkey'in
            // Data alanını sahipli tip yapıyor, varsayılan sürüm yapmıyor ve model
            // "IdentityPasskeyData anahtarsız" diye düşüyor. Program.cs:87 ile aynı değer;
            // ikisi ayrışırsa testler üretimden farklı bir modeli sınamış olur.
            .Configure<IdentityOptions>(o => o.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
            .BuildServiceProvider();

        _container = new PostgreSqlBuilder(Image)
            .WithDatabase("rota_test")
            .Build();

        try
        {
            await _container.StartAsync();
        }
        catch (Exception ex)
        {
            // Docker yok ya da imaj çekilemiyor. Kapsayıcı elde kalmasın.
            _unavailableReason = $"Docker erişilemedi ({ex.GetType().Name}: {ex.Message}).";
            await DisposeContainerAsync();
            return;
        }

        await using var db = CreateContextCore(null);

        // PostgreSQL 18 öncesinde uuidv7() yerleşik değil ve neredeyse her tablonun
        // birincil anahtarı onu varsayılan alıyor — göçlerden önce kurulmalı. Uygulamanın
        // açılışta çalıştırdığı SQL'in aynısı; kopyalanmıyor, paylaşılıyor.
        await db.Database.ExecuteSqlRawAsync(ApplicationDbContextInitializer.EnsureUuidV7Sql);
        await db.Database.MigrateAsync();
    }

    [OneTimeTearDown]
    public static async Task StopAsync()
    {
        await DisposeContainerAsync();

        if (_modelServices is not null)
        {
            await _modelServices.DisposeAsync();
            _modelServices = null;
        }
    }

    /// <summary>
    /// Katman çalışamıyorsa testi atlar. Her veritabanı testinin ilk satırı budur.
    /// </summary>
    public static void RequireDatabase()
    {
        if (_unavailableReason is not null)
            Assert.Ignore($"PostgreSQL katmanı çalıştırılamadı. {_unavailableReason}");
    }

    /// <summary>
    /// Verilen kiracı için bağlam üretir. Her test kendi <c>CompanyId</c>'siyle çalışır;
    /// kısıtların çoğu kiracıya göre kapsandığı için bu, tablo temizlemeden yalıtım sağlar.
    /// </summary>
    public static ApplicationDbContext CreateContext(Guid companyId) => CreateContextCore(companyId);

    /// <summary>
    /// Kiracısız bağlam — gece bakımı gibi arka plan işlerinin gördüğü dünya. Süzgeç
    /// <c>CurrentCompanyId == null</c> olduğunda tüm kiracıları döndürür; <c>Guid.Empty</c>
    /// bunu vermez, o da bir kiracıdır ve kendi (boş) kümesini süzer.
    /// </summary>
    public static ApplicationDbContext CreateSystemContext() => CreateContextCore(null);

    private static ApplicationDbContext CreateContextCore(Guid? companyId)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(DataSource, e =>
            {
                e.MigrationsAssembly("Rota.Migrators.PostgreSQL");
                e.UseNetTopologySuite();
            })
            .UseSnakeCaseNamingConvention()
            .UseExceptionProcessor()
            // Kalıcılık semantiğini tanımlayan üç interceptor. İyimser kilit tamamen
            // ConcurrencyVersionInterceptor'a bağlı: o olmadan Version hiç artmaz, WHERE
            // koşulu her zaman tutar ve sayaç yarışı sessizce mükerrer numara üretir.
            //
            // AuditableEntityInterceptor uzun süre dışarıda bırakılmıştı ve bu, testlerin
            // sessizce üretimden farklı davranmasına yol açıyordu: üretimde Remove() çağrısı
            // interceptor tarafından Modified'a çevrilip Deleted damgalanıyor (soft delete),
            // testlerde ise kayıt gerçekten siliniyordu. Silme koruması testlerinin
            // "kayıt artık listede yok" iddiası her iki davranışta da geçtiği için açık
            // görünmüyordu — kaydın korunduğunu doğrulayan hiçbir şey yoktu.
            //
            // Her bağlam kendi örneğini alıyor: interceptor üretilecek denetim satırlarını
            // alan olarak taşıyor, paylaşılan tek örnek eşzamanlı testlerde bu listeyi bozar.
            .AddInterceptors(
                new ConcurrencyVersionInterceptor(),
                new TenantInterceptor(new FixedUser(companyId)),
                new AuditableEntityInterceptor(new FixtureServices(companyId), new UtcDateTime()))
            // Identity, passkey'in Data alanını sahipli tip yapmak için model kurulurken
            // IdentityOptions'a bakıyor. Uygulama sağlayıcısı verilmezse o adım atlanıyor
            // ve IdentityPasskeyData anahtarsız bir varlık olarak kalıyor — model doğrulama
            // düşüyor. AddDbContext bunu üretimde kendiliğinden bağlıyor.
            .UseApplicationServiceProvider(_modelServices)
            .Options;

        return new ApplicationDbContext(options, new FixedUser(companyId));
    }

    /// <summary>
    /// Üretimdeki kurulumun aynısı: NetTopologySuite ve dinamik json. Bunlardan biri
    /// eksik olsa test ettiğimiz şey üretim değil.
    /// </summary>
    private static NpgsqlDataSource DataSource
    {
        get
        {
            if (_dataSource is not null) return _dataSource;

            var builder = new NpgsqlDataSourceBuilder(ConnectionString);
            builder.EnableDynamicJson();
            builder.UseNetTopologySuite();

            return _dataSource = builder.Build();
        }
    }

    private static async Task DisposeContainerAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
            _dataSource = null;
        }

        if (_container is null) return;

        await _container.DisposeAsync();
        _container = null;
    }

    private sealed class FixedUser(Guid? companyId) : ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;

        /// <summary>
        /// Kullanıcısız bağlam — üretimdeki arka plan işlerinin gördüğü dünya.
        ///
        /// <para>Eskiden <c>Guid.Empty</c> idi ve kimse tüketmediği için zararsız
        /// görünüyordu. Denetim interceptor'ı bağlanınca ortaya çıktı: bu değer
        /// <c>audit_trails.user_id</c> sütununa yazılıyor ve orada <c>users</c>
        /// tablosuna yabancı anahtar var — öyle bir kullanıcı olmadığı için her
        /// yazma 23503 ile düşüyordu. Alan zaten <c>Guid?</c>; doğru değer null.</para>
        /// </summary>
        public Guid? UserId => null;

        public Guid? CompanyId { get; } = companyId;
    }

    /// <summary>
    /// AuditableEntityInterceptor'ın ihtiyaç duyduğu iki hizmet. Tam bir DI kapsayıcısı
    /// kurmak yerine iki kayıtlık bir sağlayıcı: kapsayıcı bağlam başına kurulsa maliyeti
    /// her testte ödenirdi, paylaşılsa kiracı kimliği bağlamlar arasında sızardı.
    /// </summary>
    private sealed class FixtureServices(Guid? companyId) : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(ICurrentUserAccessor)) return new FixedUser(companyId);
            if (serviceType == typeof(IDbContextFactory<ApplicationDbContext>)) return new FixtureContextFactory(companyId);
            return null;
        }
    }

    /// <summary>
    /// Yalnızca hata yolunda kullanılıyor: kayıt düştüğünde interceptor denetim satırlarını
    /// yeni bir bağlamla yazmayı deniyor. Tekil kısıt testleri tam olarak bu yolu tetikliyor.
    /// </summary>
    private sealed class FixtureContextFactory(Guid? companyId) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => CreateContextCore(companyId);
    }
}

/// <summary>
/// Veritabanı testleri için ortak taban: kiracı kimliği ve bağlam üretimi.
/// </summary>
[SuppressMessage("Design", "CA1051", Justification = "Test tabanı.")]
public abstract class DatabaseTestBase
{
    /// <summary>Bu test sınıfının kiracısı — testler birbirinin verisini görmez.</summary>
    protected Guid CompanyId { get; private set; }

    [SetUp]
    public void PrepareTenant()
    {
        PostgresFixture.RequireDatabase();
        CompanyId = Guid.NewGuid();
    }

    protected ApplicationDbContext NewContext() => PostgresFixture.CreateContext(CompanyId);
}
