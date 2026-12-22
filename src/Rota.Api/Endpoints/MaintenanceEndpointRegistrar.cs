using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;

namespace Rota.Api.Endpoints;

/// <summary>
/// Bakım turu uçları.
///
/// <para>Tur zamanlayıcıdan çalışır; buradaki uç elle tetikleme içindir: dağıtım
/// sonrası birikmiş geçişleri hemen uygulamak ya da turun ne yaptığını görmek için.
/// Kayıt değiştirdiği için yönetim yetkisi ister.</para>
/// </summary>
public sealed class MaintenanceEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/maintenance").WithTags("maintenance").RequireAuthorization();

        group.MapPost("/nightly", async (INightlyMaintenanceService maintenance, CancellationToken ct) =>
                TypedResults.Ok(await maintenance.RunAsync(ct)))
            .RequireAuthorization(Permissions.LedgerManageAccount)
            .Produces<NightlyRunResult>()
            .WithSummary("Gece bakım turunu şimdi çalıştır");
    }
}
