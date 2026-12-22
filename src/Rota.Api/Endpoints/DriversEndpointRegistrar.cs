using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Drivers;
using Rota.Application.Features.Drivers.CreateDriver;
using Rota.Application.Features.Drivers.DeleteDriver;
using Rota.Application.Features.Drivers.FindClosestDrivers;
using Rota.Application.Features.Drivers.GetDriver;
using Rota.Application.Features.Drivers.GetDrivers;
using Rota.Application.Features.Drivers.GetDriverTrack;
using Rota.Application.Features.Drivers.SetDriverStatus;
using Rota.Application.Features.Drivers.UpdateDriver;
using Rota.Application.Features.Drivers.UpdateDriverLocation;

namespace Rota.Api.Endpoints;

/// <summary>Sürücü uçları (konsol). Konum güncelleme mobil sürücü uygulaması içindir (2f temeli).</summary>
public sealed class DriversEndpointRegistrar : IEndpointRegistrar
{
    public sealed record DriverLocationRequest(double Longitude, double Latitude, double? Heading, double? Speed, double? Altitude);

    /// <summary>Kimlik yoldan geldiği için gövdede yok — ikisi çelişirse hangisinin geçerli olduğu belirsiz kalırdı.</summary>
    public sealed record UpdateDriverRequest(
        string Name, string? Phone, string? Email, string? DriversLicenseNumber, Guid? VehicleId, Guid? VendorId);

    public sealed record DriverStatusRequest(string Status);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/drivers").WithTags("drivers").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, string? status = null, string? search = null) =>
                TypedResults.Ok(await sender.Send(new GetDriversQuery(page, pageSize, status, search))))
            .RequireAuthorization(Permissions.FleetOpsListDriver)
            .Produces<PaginatedResult<DriverDto>>()
            .WithSummary("Sürücüleri listele");

        group.MapGet("/closest", async (double lon, double lat, ISender sender, double radius = 6000, int limit = 10) =>
                TypedResults.Ok(await sender.Send(new FindClosestDriversQuery(lon, lat, radius, limit))))
            .RequireAuthorization(Permissions.FleetOpsListDriver)
            .Produces<IReadOnlyList<ClosestDriverDto>>()
            .WithSummary("En yakın uygun sürücüler")
            .WithDescription("Verilen konuma en yakın available+online sürücüler (adhoc atama için).");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetDriverQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewDriver)
            .Produces<DriverDto>()
            .WithSummary("Sürücü detayı");

        group.MapGet("/{id:guid}/track", async (Guid id, ISender sender, int hours = 4, int limit = 500) =>
                TypedResults.Ok(await sender.Send(new GetDriverTrackQuery(id, hours, limit))))
            .RequireAuthorization(Permissions.FleetOpsViewDriver)
            .Produces<IReadOnlyList<TrackPointDto>>()
            .WithSummary("Sürücünün konum izi")
            .WithDescription("Son N saatin Position kırıntıları, eskiden yeniye. Canlı haritada rota çizgisi.");

        group.MapPost("/", async (CreateDriverCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.FleetOpsCreateDriver)
            .WithSummary("Sürücü oluştur");

        group.MapPut("/{id:guid}", async (Guid id, UpdateDriverRequest body, ISender sender) =>
                await sender.Send(new UpdateDriverCommand(
                        id, body.Name, body.Phone, body.Email, body.DriversLicenseNumber,
                        body.VehicleId, body.VendorId))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateDriver)
            .WithSummary("Sürücü künyesini güncelle");

        group.MapPost("/{id:guid}/status", async (Guid id, DriverStatusRequest body, ISender sender) =>
                await sender.Send(new SetDriverStatusCommand(id, body.Status))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateDriver)
            .WithSummary("Sürücü durumunu değiştir")
            .WithDescription("Pasife alma da bunun bir hâli: status=inactive.");

        group.MapPost("/{id:guid}/location", async (Guid id, DriverLocationRequest body, ISender sender) =>
                await sender.Send(new UpdateDriverLocationCommand(id, body.Longitude, body.Latitude, body.Heading, body.Speed, body.Altitude))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateDriver)
            .WithSummary("Sürücü konumunu güncelle")
            .WithDescription("Konumu günceller + bir Position kırıntısı yazar.");

        // ── Giriş hesabı ────────────────────────────────────────────────────────
        // Hesap açmak sürücü künyesi düzenlemek değil, kimlik yaratmaktır: yetki
        // FleetOps'tan değil IAM'den isteniyor. Sürücü listesini düzenleyebilen bir
        // sevkiyatçı, kendi kendine giriş hesabı üretebilseydi kullanıcı yönetimi
        // konsolun bu köşesinden delinmiş olurdu.

        group.MapPost("/{id:guid}/account", async (
                Guid id, IDriverAccountService accounts, CancellationToken ct) =>
            {
                var result = await accounts.CreateAccountAsync(id, ct);

                return result.Succeeded
                    ? Results.Ok(new { email = result.Email, password = result.Password })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.IamManageUser)
            .WithSummary("Sürücüye mobil giriş hesabı aç")
            .WithDescription("Geçici parola döner; sürücü ilk girişte kendi parolasını kurar. Parola saklanmaz.");

        group.MapPost("/{id:guid}/account/reset-password", async (
                Guid id, IDriverAccountService accounts, CancellationToken ct) =>
            {
                var result = await accounts.ResetPasswordAsync(id, ct);

                return result.Succeeded
                    ? Results.Ok(new { email = result.Email, password = result.Password })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.IamManageUser)
            .WithSummary("Sürücünün parolasını sıfırla")
            .WithDescription(
                "Yeni geçici parola üretir. Sürücünün elindeki oturum anında görev uçlarını "
                + "kaybeder; yenileme jetonu da geçersizleşir.");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new DeleteDriverCommand(id));

                if (!result.Found) return Results.NotFound();

                // 409: kayıt duruyor ve istek geçerli, ama geçmişi olduğu için silinemiyor.
                // 400 dense istemci "isteğim bozuk" sanardı; burada bozuk olan bir şey yok.
                return result.Deleted
                    ? Results.NoContent()
                    : Results.Conflict(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsDeleteDriver)
            .WithSummary("Sürücü sil")
            .WithDescription("Sefer, arıza, masraf gibi geçmişi olan sürücü silinmez — 409 döner, pasife alın.");
    }
}
