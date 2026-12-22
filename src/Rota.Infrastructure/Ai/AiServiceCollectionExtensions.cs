using System.ClientModel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenAI;
using Rota.Application.Common.Interfaces;

namespace Rota.Infrastructure.Ai;

public static class AiServiceCollectionExtensions
{
    /// <summary>
    /// Asistanı kurar: <see cref="IChatClient"/>, yetenek kaydı ve orkestrasyon servisi.
    ///
    /// <para><b>Neden tek istemci:</b> her sağlayıcı için ayrı sınıf yazmak yerine
    /// <c>Microsoft.Extensions.AI</c> soyutlaması kullanılıyor. OpenAI, Anthropic ve Google'ın
    /// üçü de OpenAI sohbet protokolünü sunduğundan tek bir OpenAI istemcisi üçünü de sürüyor;
    /// sağlayıcı değiştirmek <c>Ai:Provider</c> ayarını değiştirmekten ibaret. Araç çağırma,
    /// günlükleme ve yeniden deneme gibi ortak davranışlar MEAI ara katmanlarından geliyor —
    /// sağlayıcı başına tekrar yazılmıyor.</para>
    ///
    /// <para>API anahtarı yoksa istemci yine kaydedilir ve uygulama açılır; asistan çağrı
    /// yapmadan "yapılandırılmamış" der.</para>
    /// </summary>
    public static IServiceCollection AddCopilot(this IServiceCollection services, IConfiguration configuration)
    {
        var options = AiOptions.Read(configuration);
        services.AddSingleton(options);

        services.AddSingleton<IChatClient>(provider =>
        {
            var clientOptions = new OpenAIClientOptions
            {
                Endpoint = options.Endpoint,
                NetworkTimeout = TimeSpan.FromSeconds(options.TimeoutSeconds),
            };

            // Anahtar boşken de nesne kurulur; çağrı anında sağlayıcı reddeder. Uygulamanın
            // açılışı asistanın yapılandırılmasına bağlı olmamalı.
            var credential = new ApiKeyCredential(
                options.IsConfigured ? options.ApiKey : "yapilandirilmamis");

            var openAi = new OpenAIClient(credential, clientOptions);

            // Akıl yürüten modeller /chat/completions üzerinde araç çağıramıyor; ayrıntı
            // AiOptions.ResolvedUseResponsesApi belgesinde.
#pragma warning disable OPENAI001 // Responses istemcisi henüz deneysel işaretli.
            var inner = options.ResolvedUseResponsesApi
                ? openAi.GetResponsesClient().AsIChatClient(options.ResolvedModel)
                : openAi.GetChatClient(options.ResolvedModel).AsIChatClient();
#pragma warning restore OPENAI001

            return inner
                .AsBuilder()
                // Araç çağrılarını MEAI ara katmanı yürütür — okuma yetenekleri modelin
                // ihtiyacına göre otomatik çalışır. (Yazma yetenekleri araç listesine hiç girmez.)
                .UseFunctionInvocation(
                    provider.GetRequiredService<ILoggerFactory>(),
                    c => c.MaximumIterationsPerRequest = options.MaxToolCallIterations)
                .UseLogging(provider.GetRequiredService<ILoggerFactory>())
                .Build(provider);
        });

        // Bağlam (okuma) yetenekleri
        services.AddScoped<IAiCapability, OrderCountCapability>();
        services.AddScoped<IAiCapability, OrderSamplesCapability>();
        services.AddScoped<IAiCapability, DriverAvailabilityCapability>();
        services.AddScoped<IAiCapability, VehicleStatusCapability>();
        services.AddScoped<IAiCapability, OperationsOverviewCapability>();
        services.AddScoped<IAiCapability, FinanceSummaryCapability>();
        services.AddScoped<IAiCapability, VehicleCapacityCapability>();
        services.AddScoped<IAiCapability, LoadPlanSummaryCapability>();

        // Aksiyon (yazma) yetenekleri — yalnızca kullanıcı onayıyla uygulanır
        services.AddScoped<IAiCapability, AssignOrderCapability>();
        services.AddScoped<IAiCapability, CancelOrderCapability>();
        services.AddScoped<IAiCapability, CreateInvoiceFromOrderCapability>();
        services.AddScoped<IAiCapability, CreateLoadPlanCapability>();

        services.AddScoped<IAiCapabilityRegistry, AiCapabilityRegistry>();
        services.AddScoped<ICopilotService, CopilotService>();

        // Raporlama: katalog durumsuz olduğu için tekil; motor DbContext'e bağlı olduğu için scoped.
        services.AddSingleton<Reporting.ReportCatalog>();
        services.AddSingleton<IReportCatalog>(p => p.GetRequiredService<Reporting.ReportCatalog>());
        services.AddScoped<IReportEngine, Reporting.ReportEngine>();
        services.AddScoped<IReportPlanner, ReportPlanner>();
        services.AddScoped<IReportResultBuffer, Reporting.ReportResultBuffer>();

        // Asistan panelinden de rapor sorulabilsin diye motor bir okuma yeteneği olarak sunulur.
        services.AddScoped<IAiCapability, ReportQueryCapability>();

        return services;
    }
}
