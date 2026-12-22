
using System.Globalization;
using Blazored.LocalStorage;
using Rota.Api.Client;
using Rota.ClientApp.Configurations;
using Rota.ClientApp.Services;
using Rota.ClientApp.Services.Identity;
using Rota.ClientApp.Services.Interfaces;
using Rota.ClientApp.Services.JsInterop;
using Rota.ClientApp.Services.UserPreferences;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Microsoft.Kiota.Serialization.Form;
using Microsoft.Kiota.Serialization.Json;
using Microsoft.Kiota.Serialization.Multipart;
using Microsoft.Kiota.Serialization.Text;
using MudBlazor;
using MudBlazor.Services;

namespace Rota.ClientApp;

public static class DependencyInjection
{
    public static void TryAddMudBlazor(this IServiceCollection services, IConfiguration config)
    {
        #region register MudBlazor.Services
        services.AddMudServices(config =>
        {
   
            config.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.BottomCenter;
            config.SnackbarConfiguration.NewestOnTop = false;
            config.SnackbarConfiguration.ShowCloseIcon = true;
            config.SnackbarConfiguration.VisibleStateDuration = 3000;
            config.SnackbarConfiguration.HideTransitionDuration = 500;
            config.SnackbarConfiguration.ShowTransitionDuration = 500;
            config.SnackbarConfiguration.SnackbarVariant = Variant.Filled;
        });
        services.AddMudPopoverService();
        services.AddMudBlazorSnackbar();
        services.AddMudBlazorDialog();
        services.AddMudLocalization();
        services.AddBlazoredLocalStorage();
        services.AddScoped<IStorageService, LocalStorageService>();
        services.AddScoped<IUserPreferencesService, UserPreferencesService>();
        services.AddScoped<LayoutService>();
        services.AddScoped<DialogServiceHelper>();
        #endregion
    }


    public static void AddCoreServices(this IServiceCollection services, IConfiguration configuration)
    {
        
        // Cookie and Authentication Handlers
        services.AddTransient<CookieHandler>();
        services.AddTransient<UnauthorizedResponseHandler>();

        // Scoped Services
        services.AddScoped<UserProfileStore>();
        services.AddScoped<OnlineStatusInterop>();
        services.AddScoped<DownloadFileInterop>();
        services.AddScoped<IndexedDbCache>();
        services.AddScoped<Services.Vehicles.VehicleService>();
        services.AddScoped<Services.FleetOps.OrderService>();
        services.AddScoped<Services.FleetOps.DriverService>();
        services.AddScoped<Services.FleetOps.AnalyticsService>();
        services.AddScoped<Services.FleetOps.CompanySettingsService>();
        services.AddScoped<Services.FleetOps.ShipmentRequestService>();
        services.AddScoped<Services.Identity.VknLookupService>();
        services.AddScoped<Services.FleetOps.ContactService>();
        services.AddScoped<Services.FleetOps.VendorService>();
        services.AddScoped<Services.FleetOps.PlaceService>();
        services.AddScoped<Services.FleetOps.FleetService>();
        services.AddScoped<Services.FleetOps.ServiceRateService>();
        services.AddScoped<Services.FleetOps.FuelReportService>();
        services.AddScoped<Services.FleetOps.IssueService>();
        services.AddScoped<Services.FleetOps.MaintenanceService>();
        services.AddScoped<Services.FleetOps.ServiceAreaService>();
        services.AddScoped<Services.FleetOps.OrderConfigService>();
        services.AddScoped<Services.FleetOps.FileClientService>();

        // Tarayıcının izlediği mutlak API bağlantıları tek yerden kuruluyor; göreli
        // bırakılan bağlantı uygulamanın alan adına gidip sessizce boş sekme açıyordu.
        services.AddScoped<Services.ApiLinkService>();
        services.AddScoped<Services.FleetOps.FeedbackService>();
        services.AddScoped<Services.FleetOps.DespatchAdviceService>();
        services.AddScoped<Services.FleetOps.ChargeService>();
        services.AddScoped<Services.FleetOps.DelayService>();
        services.AddScoped<Services.FleetOps.EquipmentService>();
        services.AddScoped<Services.FleetOps.NotificationApiService>();
        services.AddScoped<Services.FleetOps.NotificationState>();
        services.AddScoped<Services.FleetOps.FreightTariffService>();
        services.AddScoped<Services.FleetOps.CreditService>();
        services.AddScoped<Services.FleetOps.ShipmentExceptionService>();
        services.AddScoped<Services.FleetOps.OrderReferenceClientService>();
        services.AddScoped<Services.FleetOps.ParcelScanService>();
        services.AddScoped<Services.FleetOps.ReportService>();
        services.AddScoped<Services.FleetOps.DiscountService>();
        services.AddScoped<Services.FleetOps.ConversationService>();
        services.AddScoped<Services.FleetOps.AuditService>();
        services.AddScoped<Services.FleetOps.CurrentAccountService>();
        services.AddScoped<Services.FleetOps.InstrumentClientService>();
        services.AddScoped<Services.FleetOps.BankingClientService>();
        services.AddScoped<Services.FleetOps.FxClientService>();
        services.AddScoped<Services.FleetOps.ExpenseClientService>();
        services.AddScoped<Services.FleetOps.AssetClientService>();
        services.AddScoped<Services.FleetOps.AccountingPeriodClientService>();
        services.AddScoped<Services.FleetOps.UetdsClientService>();
        services.AddScoped<Services.FleetOps.TaxClientService>();
        services.AddScoped<Services.FleetOps.QuotationClientService>();
        services.AddScoped<Services.FleetOps.ReconciliationClientService>();
        services.AddScoped<Services.FleetOps.ComplianceClientService>();
        services.AddScoped<Services.FleetOps.DrivingHoursClientService>();
        services.AddScoped<Services.FleetOps.ContractClientService>();
        services.AddScoped<Services.FleetOps.HrClientService>();
        services.AddScoped<Services.FleetOps.PayrollClientService>();
        services.AddScoped<Services.FleetOps.InventoryClientService>();
        services.AddScoped<Services.FleetOps.PurchasingClientService>();
        services.AddScoped<Services.FleetOps.WebhookService>();
        services.AddScoped<Services.FleetOps.AlertService>();
        services.AddScoped<Services.FleetOps.ApiKeyClientService>();
        services.AddScoped<Services.FleetOps.IamClientService>();
        services.AddScoped<Services.FleetOps.OrchestratorService>();

        // Storefront (Faz 4)
        services.AddScoped<Services.FleetOps.StoreService>();
        services.AddScoped<Services.FleetOps.ProductService>();
        services.AddScoped<Services.FleetOps.GatewayService>();

        // Ledger / muhasebe (Faz 5)
        services.AddScoped<Services.FleetOps.LedgerAccountService>();
        services.AddScoped<Services.FleetOps.LedgerJournalService>();
        services.AddScoped<Services.FleetOps.LedgerInvoiceService>();
        services.AddScoped<Services.FleetOps.LedgerWalletService>();
        services.AddScoped<Services.FleetOps.LedgerReportService>();
        services.AddScoped<Services.FleetOps.CarrierSettlementService>();
        services.AddScoped<Services.FleetOps.ProfitabilityService>();

        // AI Copilot (Faz 6)
        services.AddScoped<Services.FleetOps.CopilotClientService>();
        services.AddScoped<Services.FleetOps.AiReportingService>();

        // Yük planlama (Faz 7)
        services.AddScoped<Services.FleetOps.LoadPlanService>();
        services.AddScoped<Services.FleetOps.ManifestService>();
        services.AddScoped<Services.FleetOps.ConsolidationService>();

        // Configuration
        var clientAppSettings = configuration.GetSection(ClientAppSettings.KEY).Get<ClientAppSettings>();
        services.AddSingleton(clientAppSettings!);

        // MudBlazor Integration
        services.TryAddMudBlazor(configuration);

    }

    public static void AddHttpClients(this IServiceCollection services, IConfiguration configuration)
    {
        // HttpClient Registration
        var apiServiceBuilder = services.AddHttpClient("apiservice", (sp, options) =>
        {
            var settings = sp.GetRequiredService<ClientAppSettings>();
            options.BaseAddress = new Uri(settings.ServiceBaseUrl);
        }).AddHttpMessageHandler<CookieHandler>()
          .AddHttpMessageHandler<UnauthorizedResponseHandler>();

        // ServiceDefaults'ın global standart resilience handler'ı (10s deneme/30s toplam bütçe,
        // 3 deneme) uzun süren uçlar için yetersiz — rota optimizasyonu, yük planlama ve
        // operasyon asistanının model çağrısı bu süreyi rahatça aşabiliyor ve ClientApp'te
        // TimeoutRejectedException olarak görünüyordu. "apiservice" bu yüzden daha geniş bir
        // bütçeyle ve tek retry ile çalışacak şekilde yeniden yapılandırılıyor.
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers henüz deneysel (preview) API
        apiServiceBuilder.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        apiServiceBuilder.AddStandardResilienceHandler(options =>
        {
            options.AttemptTimeout.Timeout = TimeSpan.FromMinutes(2.5);
            options.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(5);
            options.Retry.MaxRetryAttempts = 1;
            // CircuitBreaker.SamplingDuration en az 2 x AttemptTimeout olmak zorunda (validasyon
            // kuralı) — AttemptTimeout uzatıldığı için bu da orantılı şekilde büyütülüyor.
            options.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(6);
        });

        // ApiClient
        services.AddScoped<ApiClient>(sp =>
        {
            ApiClientBuilder.RegisterDefaultSerializer<JsonSerializationWriterFactory>();
            ApiClientBuilder.RegisterDefaultSerializer<TextSerializationWriterFactory>();
            ApiClientBuilder.RegisterDefaultSerializer<FormSerializationWriterFactory>();
            ApiClientBuilder.RegisterDefaultSerializer<MultipartSerializationWriterFactory>();
            ApiClientBuilder.RegisterDefaultDeserializer<JsonParseNodeFactory>();
            ApiClientBuilder.RegisterDefaultDeserializer<TextParseNodeFactory>();
            ApiClientBuilder.RegisterDefaultDeserializer<FormParseNodeFactory>();

            var settings = sp.GetRequiredService<ClientAppSettings>();
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var httpClient = httpClientFactory.CreateClient("apiservice");
            var authProvider = new AnonymousAuthenticationProvider();
            var requestAdapter = new HttpClientRequestAdapter(authProvider, httpClient: httpClient);
            var apiClient = new ApiClient(requestAdapter);

            if (!string.IsNullOrEmpty(settings.ServiceBaseUrl))
            {
                requestAdapter.BaseUrl = settings.ServiceBaseUrl;
            }

            return apiClient;
        });

        // ApiClient Service
        services.AddScoped<ApiClientServiceProxy>();
    }

    public static void AddAuthenticationAndLocalization(this IServiceCollection services, IConfiguration configuration)
    {
        // Authentication and Authorization
        services.AddAuthorizationCore();
        services.AddCascadingAuthenticationState();
        services.AddOidcAuthentication(options =>
        {
            configuration.Bind("Local", options.ProviderOptions);
        });
        services.AddScoped<AuthenticationStateProvider, CookieAuthenticationStateProvider>();
        services.AddScoped(sp => (ISignInManagement)sp.GetRequiredService<AuthenticationStateProvider>());

    }

    public static async Task InitializeCultureAsync(this WebAssemblyHost app, string storageKey = "_Culture")
    {
        var storageService = app.Services.GetRequiredService<IStorageService>();
        var languageCode = await storageService.GetItemAsync<string>(storageKey);
        var culture = new CultureInfo(languageCode ?? CultureInfo.CurrentCulture.Name);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }
}

