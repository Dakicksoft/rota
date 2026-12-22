using Mediator;
using Microsoft.AspNetCore.Mvc;
using Rota.Application.Common.Security;
using Rota.Application.Features.Companies;

namespace Rota.Api.Endpoints;

/// <summary>Şirket ayarları uçları (konsol).</summary>
public sealed class CompanySettingsEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/company").WithTags("company").RequireAuthorization();

        group.MapGet("/settings", async (ISender sender) =>
                await sender.Send(new GetCompanySettingsQuery()) is { } settings
                    ? Results.Ok(settings)
                    : Results.NotFound())
            .RequireAuthorization(Permissions.CompanyViewSettings)
            .Produces<CompanySettingsDto>()
            .WithSummary("Şirket ayarlarını getir")
            .WithDescription("Yasal unvan, VKN, saat dilimi ve değiştirilemeyen kimlik bilgileri.");

        // Değiştirme ayrı izinde: görüntüleme yöneticide de var, değiştirme yalnızca
        // sahipte. Yasal unvan ve VKN faturaya birebir geçiyor, saat dilimi ise bütün
        // belgelerdeki saatleri kaydırıyor.
        group.MapPut("/settings", async (
                [FromBody] UpdateCompanySettingsCommand command, ISender sender) =>
            {
                var result = await sender.Send(command);

                // 422: istek biçimsel olarak doğru ama içeriği kabul edilemez
                // (geçersiz VKN, başkasına ait numara, tanınmayan saat dilimi).
                return result.Updated
                    ? Results.NoContent()
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.CompanyManageSettings)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithSummary("Şirket ayarlarını güncelle")
            .WithDescription("Yasal unvan, VKN ve saat dilimini değiştirir. Yalnızca şirket sahibi.");

        group.MapPost("/portal-key", async (ISender sender) =>
                await sender.Send(new RegeneratePortalKeyCommand()) is { } key
                    ? Results.Ok(new { key })
                    : Results.NotFound())
            .RequireAuthorization(Permissions.CompanyManageSettings)
            .WithSummary("Portal anahtarını üret / yenile")
            .WithDescription("Kurumsal müşteri portalının kiracı anahtarı. Yenileme mevcut oturumları düşürmez.");

        // Alan adı ayrı uçta: müşterinin markası olan adres, unvan ya da saat dilimi
        // düzenlenirken yanlışlıkla değişmemeli.
        group.MapPut("/portal-host", async (PortalHostBody body, ISender sender) =>
            {
                var result = await sender.Send(new SetPortalHostCommand(body.Host));

                return result.Ok
                    ? Results.Ok(new { host = result.Host })
                    : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.CompanyManageSettings)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithSummary("Portal alan adını belirle")
            .WithDescription("Boş gönderilirse kaldırılır; portal yol parçasına döner.");
    }

    public sealed record PortalHostBody(string? Host);
}
