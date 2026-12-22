// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Rota.Application.Common.Contracts;
using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Persistence.Seed;
using Rota.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rota.Infrastructure.Persistence.Interceptors;
using Rota.Infrastructure.Configurations;
using Microsoft.Extensions.Options;
using Rota.Infrastructure.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Services;
using Rota.Infrastructure.Ai;
using Npgsql;
using ZiggyCreatures.Caching.Fusion;

namespace Rota.Infrastructure;

public static class DependencyInjection
{
    private const string DATABASE_SETTINGS_KEY = "DatabaseSettings";
    private const string NPGSQL_ENABLE_LEGACY_TIMESTAMP_BEHAVIOR = "Npgsql.EnableLegacyTimestampBehavior";
    private const string POSTGRESQL_MIGRATIONS_ASSEMBLY = "Rota.Migrators.PostgreSQL";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddDatabase(configuration)
            .AddFusionCacheService()
            .AddScoped<IExcelService, ExcelService>()
            .AddSingleton<ICargoSheetService, CargoSheetService>()
            .AddSingleton<IApiKeyService, ApiKeyService>()
            // Storefront müşteri kimlik doğrulaması — DbContext'e bağlı olduğu için scoped.
            .AddScoped<ICustomerAuthService, CustomerAuthService>()
            // Sürücülerin mobil uygulama hesapları (UserManager + DbContext).
            .AddScoped<IDriverAccountService, DriverAccountService>();

        services.AddFileStorage(configuration);
        services.AddGeoProviders(configuration);
        services.AddOrchestration(configuration);
        services.AddPaymentGateways();
        services.AddScoped<ILedgerService, Ledger.LedgerService>();
        services.AddScoped<IInvoiceService, Ledger.InvoiceService>();
        services.AddScoped<IWalletService, Ledger.WalletService>();
        services.AddScoped<ICarrierSettlementService, Ledger.CarrierSettlementService>();
        services.AddScoped<IProfitabilityService, Ledger.ProfitabilityService>();
        services.AddScoped<IInstrumentService, Ledger.InstrumentService>();
        services.AddScoped<IBankStatementService, Ledger.BankStatementService>();

        // Döviz: kur tablosu yalnızca istendiğinde TCMB'ye çıkar, kur sorgusu her zaman
        // yereldeki bültenden okunur — muhasebe kaydı ağa bağımlı olmamalı.
        services.AddHttpClient<IExchangeRateService, Ledger.ExchangeRateService>(client =>
            client.Timeout = TimeSpan.FromSeconds(15));
        services.AddScoped<IExchangeDifferenceService, Ledger.ExchangeDifferenceService>();
        services.AddScoped<IExpenseService, Ledger.ExpenseService>();
        services.AddScoped<IFixedAssetService, Ledger.FixedAssetService>();
        services.AddScoped<IAccountingPeriodService, Ledger.AccountingPeriodService>();
        services.AddScoped<INumberSequenceService, Persistence.NumberSequenceService>();
        services.AddScoped<IVatSettlementService, Ledger.VatSettlementService>();
        services.AddScoped<IHolidayService, People.HolidayService>();
        services.AddScoped<ICouplingService, Compliance.CouplingService>();
        services.AddScoped<ITelematicsService, Telematics.TelematicsService>();
        services.AddScoped<IQuotationService, Sales.QuotationService>();
        services.AddScoped<IMaintenancePlanService, Telematics.MaintenancePlanService>();
        services.AddScoped<ITerminationService, People.TerminationService>();
        services.AddScoped<IDoubtfulReceivableService, Ledger.DoubtfulReceivableService>();
        services.AddScoped<IComplianceService, Compliance.ComplianceService>();
        services.Configure<DrivingHoursSettings>(configuration.GetSection(DrivingHoursSettings.Key));
        services.AddScoped<IDrivingHoursService, Compliance.DrivingHoursService>();
        services.AddScoped<IContractService, Compliance.ContractService>();
        services.AddScoped<IHumanResourcesService, People.HumanResourcesService>();
        services.AddScoped<IPayrollService, People.PayrollService>();
        services.AddScoped<IInventoryService, Inventory.InventoryService>();
        services.AddScoped<IPurchasingService, Inventory.PurchasingService>();
        services.AddScoped<IBaBsService, Ledger.BaBsService>();
        services.AddScoped<IReconciliationService, Ledger.ReconciliationService>();

        // Ek hizmet ücretleri ve yakıt farkı (Adım 2)
        services.AddScoped<IChargeService, Pricing.ChargeService>();

        // Parsiyel konsolidasyon (Adım 3)
        services.AddScoped<IConsolidationService, Orchestration.ConsolidationService>();

        // Randevu gecikmeleri ve sorumluluk (Adım 4)
        services.AddScoped<IDelayService, Orchestration.DelayService>();

        // U-ETDS eşya bildirimi. Gönderim varsayılan olarak kapalıdır (Uetds:Enabled);
        // kapalıyken bildirim hazırlanıp doğrulanır ama bakanlığa istek gitmez.
        services.Configure<Compliance.UetdsSettings>(configuration.GetSection(Compliance.UetdsSettings.Key));
        services.AddHttpClient<IUetdsService, Compliance.UetdsService>(client =>
            client.Timeout = TimeSpan.FromSeconds(45));

        // e-Fatura/e-Arşiv — entegratör çağrısı için typed HttpClient; gönderim varsayılan olarak
        // kapalıdır (EInvoice:Enabled), yalnızca UBL-TR XML üretilir.
        services.Configure<EInvoice.EInvoiceSettings>(configuration.GetSection(EInvoice.EInvoiceSettings.Key));

        // Taşıma katmanı takılabilir: mevzuat kodu (UBL-TR üretimi, senaryo seçimi) her
        // entegratörde aynı, gönderim ise seçilen sağlayıcının sözleşmesine bağlı.
        // Gönderim kapalıyken belge hazırlanmış kalır; sahte "gönderildi" üretilmez.
        var eInvoiceEnabled = configuration
            .GetSection(EInvoice.EInvoiceSettings.Key).GetValue<bool>("Enabled");

        if (eInvoiceEnabled)
            services.AddHttpClient<IEInvoiceIntegrator, EInvoice.GenericRestEInvoiceIntegrator>(client =>
                client.Timeout = TimeSpan.FromSeconds(30));
        else
            services.AddScoped<IEInvoiceIntegrator, EInvoice.DisabledEInvoiceIntegrator>();

        services.AddHttpClient<IEInvoiceService, EInvoice.GibEInvoiceService>(client =>
            client.Timeout = TimeSpan.FromSeconds(30));

        // VKN → unvan çözümü. Aynı takılabilir desen: bağlı sağlayıcı yoksa kapalı
        // adaptör devrede ve unvanı kullanıcı elle yazar.
        //
        // Varsayılan kapalı çünkü GİB'in İVD ucu anonim sorguya açık değil; sabit
        // oturum anahtarı gerektiriyor. Anahtar olmadan açmak, her kayıtta boşuna
        // bir dış istek atıp zaman aşımını beklemek olurdu.
        services.Configure<Compliance.VknLookupSettings>(
            configuration.GetSection(Compliance.VknLookupSettings.Key));

        var vknLookupEnabled = configuration
            .GetSection(Compliance.VknLookupSettings.Key).GetValue<bool>("Enabled");

        if (vknLookupEnabled)
            services.AddHttpClient<IVknLookup, Compliance.GibVknLookup>(client =>
            {
                client.BaseAddress = new Uri(configuration
                    .GetSection(Compliance.VknLookupSettings.Key)["BaseUrl"] ?? "https://ivd.gib.gov.tr");
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Rota/1.0");
            });
        else
            services.AddScoped<IVknLookup, Compliance.DisabledVknLookup>();

        // e-İrsaliye aynı entegratör yapılandırmasını (EInvoice) kullanır — aynı mükellef
        // hem fatura hem irsaliye keser, VKN'yi iki yerde tutmanın anlamı yok.
        services.AddHttpClient<IDespatchAdviceService, EInvoice.GibDespatchAdviceService>(client =>
            client.Timeout = TimeSpan.FromSeconds(30));

        // E-posta (Resend). Anahtar yapılandırılmamışsa gönderim sessizce atlanır ve uyarı
        // loglanır — müşteri doğrulama/parola akışları geliştirmede de çalışmayı sürdürür.
        services.AddHttpClient<IEmailService, Email.ResendEmailService>(client =>
            client.Timeout = TimeSpan.FromSeconds(15));

        // SMS ve bildirim (Adım 8). Sms:Enabled=false iken sağlayıcıya istek gitmez ve
        // gönderim atlanır — geliştirmede SMS kredisi harcanmaz.
        services.Configure<Notifications.SmsSettings>(configuration.GetSection(Notifications.SmsSettings.Key));
        services.AddHttpClient<ISmsService, Notifications.NetgsmSmsService>(client =>
            client.Timeout = TimeSpan.FromSeconds(20));
        services.AddScoped<INotificationService, Notifications.NotificationService>();

        // Webhook ve uyarı motoru (Adım 9). İstemci zaman aşımı kısa: müşterinin yavaş
        // uç noktası bizim isteğimizi bekletmemeli, başarısız gönderim kuyruğa düşer.
        services.AddHttpClient<IWebhookPublisher, Webhooks.WebhookPublisher>(client =>
            client.Timeout = TimeSpan.FromSeconds(10));
        services.AddScoped<IAlertEngine, Alerts.AlertEngine>();

        // Rapor PDF'i (QuestPDF). Community lisansı yıllık cirosu 1 milyon doların
        // altındaki şirketler için ücretsiz; eşiği aşan kullanımda ticari lisans gerekir.
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        services.AddScoped<IPdfReportService, Reports.QuestPdfReportService>();
        services.AddScoped<IDocumentPdfService, Reports.QuestPdfDocumentService>();
        services.AddHostedService<Alerts.AlertBackgroundService>();

        // Gece bakım turu: vade işaretleme, sözleşme dolumu, mutabakat zaman aşımı,
        // bakiye denetimi ve kur çekimi. Bu geçişler kimse bir şey yapmadığı için doğar;
        // olay tabanlı tetiklemeyle yakalanamazlar.
        services.Configure<Housekeeping.NightlyMaintenanceSettings>(
            configuration.GetSection(Housekeeping.NightlyMaintenanceSettings.Key));
        services.AddScoped<INightlyMaintenanceService, Housekeeping.NightlyMaintenanceService>();
        services.AddHostedService<Housekeeping.NightlyMaintenanceBackgroundService>();

        services.AddCopilot(configuration);
        services.AddPacking(configuration);

        return services;
    }

    private static IServiceCollection AddDatabase(this IServiceCollection services,
        IConfiguration configuration)
    {
        // Eksik ya da hatalı veritabanı ayarı açılışta durdurur. Ayarı tembel doğrulamak,
        // hatanın ilk sorguya kadar gizlenmesi demekti: uygulama sağlıklı görünüp ilk
        // kullanıcı isteğinde patlıyordu.
        services.AddOptions<DatabaseSettings>()
            .Bind(configuration.GetSection(DATABASE_SETTINGS_KEY))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton(s => s.GetRequiredService<IOptions<DatabaseSettings>>().Value);
        services.AddScoped<IDateTime, UtcDateTime>()
            .AddScoped<ICurrentUserContext, CurrentUserContext>();
        // Belge/rapor tarihleri şirketin saatiyle gösteriliyor; sunucunun dilimi
        // kullanılamaz çünkü konteynerde TZ ayarlı değil (yani UTC).
        services.AddScoped<ICompanyClock, Services.CompanyClock>();

        services.AddScoped<ICurrentUserAccessor, CurrentUserAccessor>()
            .AddScoped<ICurrentUserContextSetter, CurrentUserContextSetter>()
            .AddScoped<ICurrentUserAccessor, CurrentUserAccessor>()
            .AddScoped<IAdminGate, AdminGate>()
            .AddScoped<IPdfPageImageExtractor, Pdf.PdfPageImageExtractor>()
            .AddScoped<ISaveChangesInterceptor, AuditableEntityInterceptor>()
            .AddScoped<ISaveChangesInterceptor, DispatchDomainEventsInterceptor>()
            .AddScoped<ISaveChangesInterceptor, TenantInterceptor>()
            .AddScoped<ISaveChangesInterceptor, ConcurrencyVersionInterceptor>();


        // Bağlantı havuzu veri kaynağına ait olduğu için kaynak uygulama ömrü boyunca tektir.
        // Aşağıdaki seçenek geri çağrısı kapsam başına çalışır; kaynağı orada kurmak her
        // isteğe ayrı havuz açıyor ve sunucuyu "too many clients" ile düşürüyordu. Kapanışta
        // kaynağı DI kapsayıcısı bırakır.
        services.AddSingleton(p =>
            CreateNpgsqlDataSource(p.GetRequiredService<IOptions<DatabaseSettings>>().Value.ConnectionString));

        // Bellek içi veritabanına düşme yolu bilinçli olarak yok. Tek bir yapılandırma
        // bayrağıyla tüm uygulamanın kalıcılığı olmayan belleğe geçmesi, üretimde her
        // yeniden başlatmada verinin buharlaşması demekti; test ihtiyacı zaten test
        // projesinin kendi bağlamıyla karşılanıyor.
        services.AddDbContext<ApplicationDbContext>((p, m) =>
        {
            var databaseSettings = p.GetRequiredService<IOptions<DatabaseSettings>>().Value;
            m.AddInterceptors(p.GetServices<ISaveChangesInterceptor>());
            m.UseExceptionProcessor(databaseSettings.DBProvider);
            m.UseDatabase(databaseSettings.DBProvider, p);
        });


        services.AddScoped<IDbContextFactory<ApplicationDbContext>, BlazorContextFactory<ApplicationDbContext>>();
        services.AddScoped<IApplicationDbContext>(provider =>
            provider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>().CreateDbContext());
        services.AddScoped<ApplicationDbContextInitializer>();


        return services;
    }

    private static NpgsqlDataSource CreateNpgsqlDataSource(string connectionString)
    {
        // Npgsql bu anahtarı tip eşlemesi ilk kurulurken okur; kaynaktan önce açılmalı.
        AppContext.SetSwitch(NPGSQL_ENABLE_LEGACY_TIMESTAMP_BEHAVIOR, true);

        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
        dataSourceBuilder.EnableDynamicJson();
        dataSourceBuilder.UseNetTopologySuite();
        return dataSourceBuilder.Build();
    }

    private static DbContextOptionsBuilder UseDatabase(this DbContextOptionsBuilder builder, string dbProvider,
        IServiceProvider provider)
    {
        switch (dbProvider.ToLowerInvariant())
        {
            case DbProviderKeys.Npgsql:
                builder.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>(),
                        e =>
                        {
                            e.MigrationsAssembly(POSTGRESQL_MIGRATIONS_ASSEMBLY);
                            e.UseNetTopologySuite();
                        })
                    .UseSnakeCaseNamingConvention();
                break;
            default:
                // DatabaseSettings doğrulaması bunu açılışta yakalar; burası son savunma.
                throw new InvalidOperationException(
                    $"Desteklenmeyen veritabanı sağlayıcısı: {dbProvider}");
        }

        return builder;
    }

    private static DbContextOptionsBuilder UseExceptionProcessor(this DbContextOptionsBuilder builder,
        string dbProvider)
    {
        switch (dbProvider.ToLowerInvariant())
        {
            case DbProviderKeys.Npgsql:
                EntityFramework.Exceptions.PostgreSQL.ExceptionProcessorExtensions.UseExceptionProcessor(builder);
                return builder;
            default:
                // DatabaseSettings doğrulaması bunu açılışta yakalar; burası son savunma.
                throw new InvalidOperationException(
                    $"Desteklenmeyen veritabanı sağlayıcısı: {dbProvider}");
        }
    }


    private static IServiceCollection AddFileStorage(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<FileStorageSettings>(configuration.GetSection(FileStorageSettings.Key));

        // Üç arka uç da kayıtlı. Sebebi geçmiş: varsayılan disk değiştiğinde eski
        // dosyalar okunamaz hâle gelmemeli — her dosya kendi diskinden okunur
        // (IFileStorageRegistry). Kayıt tembel; kullanılmayan arka uç oluşturulmaz.
        services.AddSingleton<LocalFileStorage>();
        services.AddSingleton<MinioFileStorage>();
        services.AddScoped<DatabaseFileStorage>();

        services.AddScoped<IFileStorageRegistry, FileStorageRegistry>();

        // Yeni yüklemelerin gideceği depo; varsayılan veritabanı, çünkü dosya kaydı ile
        // içeriği aynı yedeğin içinde durur ve kurtarmada ikisi ayrışmaz.
        services.AddScoped<IFileStorage>(p => p.GetRequiredService<IFileStorageRegistry>().Default);

        return services;
    }

    private static IServiceCollection AddGeoProviders(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<GeoProviderSettings>(configuration.GetSection(GeoProviderSettings.Key));
        var settings = configuration.GetSection(GeoProviderSettings.Key).Get<GeoProviderSettings>() ?? new GeoProviderSettings();

        // Geocoding (şimdilik Nominatim) — Nominatim politikası User-Agent ister.
        services.AddHttpClient<IGeocodingService, Geo.NominatimGeocodingService>(client =>
        {
            client.BaseAddress = new Uri(settings.NominatimBaseUrl);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(settings.UserAgent);
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        // Routing (OSRM).
        services.AddHttpClient<IRoutingService, Geo.OsrmRoutingService>(client =>
        {
            client.BaseAddress = new Uri(settings.OsrmBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        // Mesafe matrisi: rota optimizasyonuna beslenir. OSRM gerçek karayolu mesafesi verir ve
        // ulaşılamazsa kendi içinde kuş uçuşuna düşer; varsayılan doğrudan kuş uçuşudur.
        if (string.Equals(settings.DistanceMatrix, "osrm", StringComparison.OrdinalIgnoreCase))
            services.AddHttpClient<IDistanceMatrixProvider, Geo.OsrmDistanceMatrixProvider>(client =>
            {
                client.BaseAddress = new Uri(settings.OsrmBaseUrl);
                client.Timeout = TimeSpan.FromSeconds(20);
            });
        else
            services.AddSingleton<IDistanceMatrixProvider, Geo.HaversineDistanceMatrixProvider>();

        return services;
    }

    /// <summary>
    /// Ödeme sağlayıcıları. Hepsi kayıtlıdır; hangisinin kullanılacağı geçidin (<c>Gateway</c>)
    /// tipine göre <see cref="IPaymentGatewayResolver"/> ile çalışma anında seçilir — kimlik
    /// bilgileri de geçit kaydından gelir, uygulama ayarlarından değil (mağaza başına farklı hesap).
    /// </summary>
    private static IServiceCollection AddPaymentGateways(this IServiceCollection services)
    {
        services.AddSingleton<IPaymentGateway, Payments.CashPaymentGateway>();

        services.AddHttpClient<IPaymentGateway, Payments.IyzicoPaymentGateway>(client =>
            client.Timeout = TimeSpan.FromSeconds(30));

        services.AddHttpClient<IPaymentGateway, Payments.PayTRPaymentGateway>(client =>
            client.Timeout = TimeSpan.FromSeconds(30));

        services.AddSingleton<IPaymentGatewayResolver, Payments.PaymentGatewayResolver>();
        return services;
    }

    /// <summary>
    /// Yük yerleştirme motoru. Varsayılan tavlama benzetimidir (daha sıkı yerleşim, plan başına
    /// yüzlerce ms); <c>Packing:Engine=extreme-point</c> ile yalnız hızlı sezgisel kullanılır.
    /// </summary>
    private static IServiceCollection AddPacking(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(Packing.PackingSettings.Key).Get<Packing.PackingSettings>()
                       ?? new Packing.PackingSettings();
        services.AddSingleton(settings);

        // Bilinmeyen değer varsayılana (tavlama) düşer; hızlı motor yalnız açıkça istenirse.
        if (string.Equals(settings.Engine, "extreme-point", StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IBinPackingEngine, Packing.ExtremePointBinPackingEngine>();
        else
            services.AddSingleton<IBinPackingEngine, Packing.SimulatedAnnealingBinPackingEngine>();

        return services;
    }

    private static IServiceCollection AddOrchestration(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<OrchestrationSettings>(configuration.GetSection(OrchestrationSettings.Key));
        var settings = configuration.GetSection(OrchestrationSettings.Key).Get<OrchestrationSettings>() ?? new OrchestrationSettings();

        if (string.Equals(settings.Optimizer, "vroom", StringComparison.OrdinalIgnoreCase))
            services.AddHttpClient<IRouteOptimizer, Orchestration.VroomRouteOptimizer>(client =>
            {
                client.BaseAddress = new Uri(settings.VroomBaseUrl);
                client.Timeout = TimeSpan.FromSeconds(30);
            });
        else if (string.Equals(settings.Optimizer, "ortools", StringComparison.OrdinalIgnoreCase))
            // OR-Tools yerel çözücüdür (dış servis gerekmez); atama ve sıralamayı birlikte
            // çözdüğü için greedy'den daha iyi rota üretir, karşılığında daha yavaştır.
            services.AddSingleton<IRouteOptimizer, Orchestration.OrToolsRouteOptimizer>();
        else
            services.AddSingleton<IRouteOptimizer, Orchestration.GreedyRouteOptimizer>();

        return services;
    }

    private static IServiceCollection AddFusionCacheService(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddFusionCache()
            .WithDefaultEntryOptions(new FusionCacheEntryOptions
            {
                // Absolute TTL for the item
                Duration = TimeSpan.FromMinutes(60),

                // ---- Resilience: fail-safe & timeouts ----
                IsFailSafeEnabled = true, // Serve a recent value if the backend is flaky
                FailSafeMaxDuration = TimeSpan.FromHours(3), // Allow using a stale value for up to 3h during incidents
                FailSafeThrottleDuration =
                    TimeSpan.FromSeconds(30), // After a failure, keep serving stale for 30s to avoid hammering deps

                // Factory (loader) timeouts: keep requests snappy under slow dependencies
                FactorySoftTimeout = TimeSpan.FromMilliseconds(300), // ~your P95 latency to the data source
                FactoryHardTimeout =
                    TimeSpan.FromSeconds(2), // 1.5–2s hard cap; fail fast rather than dragging the request

                // ---- Anti-stampede ----
                JitterMaxDuration = TimeSpan.FromSeconds(30), // Spread expirations (~10% of Duration; cap at 30s)
                LockTimeout =
                    TimeSpan.FromMilliseconds(800), // Wait briefly for a single refresher; others don’t dog-pile

                // ---- Proactive refresh ----
                EagerRefreshThreshold =
                    0.8f, // When 80% of TTL has elapsed, return current value and refresh in background
            });
        return services;
    }

    public static async Task InitializeDatabaseAsync(this IHost host)
    {
        using var scope = host.Services.CreateScope();
        var initializer = scope.ServiceProvider.GetRequiredService<ApplicationDbContextInitializer>();
        await initializer.InitialiseAsync().ConfigureAwait(false);

        var env = host.Services.GetRequiredService<IHostEnvironment>();
        var configuration = host.Services.GetRequiredService<IConfiguration>();

        // Demo tohumu parolası ve anahtarları bu depoda yazılı hesaplar açar; bu yüzden
        // geliştirme dışında yalnızca açıkça istenirse (Seed:DemoData=true) çalışır.
        var includeDemoData = env.IsDevelopment() || configuration.GetValue<bool>("Seed:DemoData");
        await initializer.SeedAsync(includeDemoData).ConfigureAwait(false);
    }
}

internal class DbProviderKeys
{
    public const string Npgsql = "postgresql";
}
