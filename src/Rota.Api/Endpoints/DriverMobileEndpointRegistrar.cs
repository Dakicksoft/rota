using System.Security.Claims;
using CleanArchitecture.Blazor.Infrastructure.Extensions;
using Mediator;
using Microsoft.AspNetCore.Identity;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Compliance;
using Rota.Application.Features.Conversations;
using Rota.Application.Features.Drivers.Mobile;
using Rota.Application.Features.Drivers.SetDriverStatus;
using Rota.Application.Features.Drivers.UpdateDriverLocation;
using Rota.Application.Features.LoadPlans;
using Rota.Application.Features.Orders.Scanning;
using Rota.Application.Features.Orders.UpdateActivity;
using Microsoft.Extensions.Options;
using Rota.Infrastructure.Configurations;
using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Mobil sürücü uygulamasının API'si.
///
/// <para><b>Kimlik:</b> ASP.NET Identity taşıyıcı jetonu (<c>Authorization: Bearer …</c>),
/// <c>POST /login</c> ile alınıyor. Yerel uygulama çerez taşıyamıyor; jeton modu bunun için
/// açık.</para>
///
/// <para><b>Yetki konsol izinlerinden gelmiyor.</b> Her istek önce kullanıcının bir sürücü
/// kaydı olup olmadığına bakıyor; yoksa 403. Sürücünün konsolda hiçbir izni olmasa da bu
/// uçları kullanabiliyor, tersi de geçerli: konsol yöneticisi sürücü değilse buraya
/// giremiyor.</para>
///
/// <para><b>Sipariş kapsamı:</b> sipariş kimliği alan her uç, siparişin gerçekten bu
/// sürücüye atandığını doğruluyor. Doğrulama olmasaydı sürücü, kimliğini ele geçirdiği
/// herhangi bir siparişi teslim edilmiş işaretleyebilirdi.</para>
/// </summary>
public sealed class DriverMobileEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/driver/v1")
            .WithTags("driver-mobile")
            .RequireAuthorization(policy => policy
                .AddAuthenticationSchemes(IdentityConstants.BearerScheme)
                .RequireAuthenticatedUser());

        // ── Sürücü ──────────────────────────────────────────────────────────────

        group.MapGet("/me", async (ClaimsPrincipal user, ISender sender) =>
                await ResolveAsync(user, sender) is { } driver
                    ? Results.Ok(driver)
                    : Forbidden())
            .Produces<DriverProfileDto>()
            .WithSummary("Oturumu açan sürücünün kaydı");

        // Parola değiştirme, geçici parola kilidinin dışında kalan tek yazma ucu: kilidi
        // açan işlem kilide takılsaydı sürücü hiçbir zaman içeri giremezdi.
        group.MapPost("/password", async (
                ClaimsPrincipal user, DriverPasswordBody body,
                IDriverAccountService accounts, ISender sender, CancellationToken ct) =>
            {
                if (await ResolveAsync(user, sender) is null) return Forbidden();
                if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                    return Forbidden();

                var result = await accounts.ChangeOwnPasswordAsync(
                    userId, body.CurrentPassword, body.NewPassword, ct);

                return result.Succeeded
                    ? Results.NoContent()
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .WithSummary("Kendi parolasını değiştir")
            .WithDescription("Geçici parolayla açılan hesapta ilk girişte zorunlu.");

        group.MapPost("/status", async (ClaimsPrincipal user, DriverStatusBody body, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();

                // Kaynak sürücü: beyanı kendisi yapıyor. Konsoldan yapılan aynı
                // değişiklik "elle giriş" olarak işaretleniyor.
                return await sender.Send(new SetDriverStatusCommand(
                        driver.Id, body.Status, DutySource.Driver))
                    ? Results.NoContent()
                    : Results.NotFound();
            })
            .WithSummary("Müsaitlik durumunu değiştir")
            .WithDescription("Çalışma-dinlenme kaydı da bu uçtan üretiliyor (AETR).");

        // Sürücünün kendi AETR durumu. Takograf ya da entegrasyon yokken süreyi üreten
        // kişi sürücünün kendisi; ne kadar kaldığını göremezse beyanı körlemesine yapıyor
        // ve sınırı ancak aştıktan sonra öğreniyor. Ceza da sürücüye kesiliyor.
        group.MapGet("/hours", async (ClaimsPrincipal user, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();

                return await sender.Send(new GetDriverHoursQuery(driver.Id)) is { } hours
                    ? Results.Ok(hours)
                    : Results.NotFound();
            })
            .Produces<DrivingHoursDto>()
            .WithSummary("Kendi çalışma-dinlenme durumu")
            .WithDescription("Kalan sürüş süresi, mola ve günlük dinlenme durumu.");

        // Konum ayrı bir uçta: durum değişimine bağlamak, sürücü saatlerce aynı durumda
        // kalırken konumunun donması demekti.
        group.MapPost("/location", async (ClaimsPrincipal user, DriverLocationBody body, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();

                return await sender.Send(new UpdateDriverLocationCommand(
                        driver.Id, body.Longitude, body.Latitude, body.Heading, body.Speed, body.Altitude))
                    ? Results.NoContent()
                    : Results.NotFound();
            })
            .WithSummary("Konum bildir")
            .WithDescription("Uygulama arka planda düzenli aralıkla çağırıyor.");

        // ── Sohbet ──────────────────────────────────────────────────────────────
        // Konsolun konuşma uçları konuşma kimliğiyle çalışıyor ve çerez şemasına bağlı;
        // ikisi de mobil için uygun değil. Buradaki uçlar konuşmayı oturumdaki sürücüden
        // buluyor: sürücünün başka bir konuşmaya erişmesinin yolu yok.

        group.MapGet("/messages", async (ClaimsPrincipal user, ISender sender, int limit = 100) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();

                return Results.Ok(await sender.Send(new GetDriverChatQuery(driver.Id, limit)));
            })
            .Produces<DriverChatDto>()
            .WithSummary("Sürücünün kendi konuşması")
            .WithDescription("Mesajlar eskiden yeniye. Konuşma hiç açılmamışsa boş liste döner.");

        group.MapGet("/messages/unread", async (ClaimsPrincipal user, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();

                return Results.Ok(new { count = await sender.Send(new GetDriverUnreadCountQuery(driver.Id)) });
            })
            .WithSummary("Okunmamış mesaj sayısı")
            .WithDescription("Görev listesindeki rozet; mesajların tamamını çekmeden.");

        group.MapPost("/messages", async (ClaimsPrincipal user, DriverMessageBody body, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();

                // Yazar sabit: gövdeden alınsaydı sürücü, operasyon adına mesaj yazabilirdi.
                return await sender.Send(new SendChatMessageCommand(
                        driver.Id, body.Body, ChatAuthor.Driver, body.OrderId,
                        Latitude: body.Latitude, Longitude: body.Longitude)) is { } message
                    ? Results.Ok(message)
                    : Results.UnprocessableEntity(new { error = "Mesaj gönderilemedi." });
            })
            .Produces<ConversationMessageDto>()
            .WithSummary("Operasyona mesaj gönder");

        group.MapPost("/messages/read", async (ClaimsPrincipal user, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();

                await sender.Send(new MarkDriverChatReadCommand(driver.Id));
                return Results.NoContent();
            })
            .WithSummary("Konuşmayı okundu işaretle")
            .WithDescription("Konuşma yoksa da başarılı sayılıyor: okunacak bir şey yok demektir.");

        // ── Görevler ────────────────────────────────────────────────────────────

        group.MapGet("/tasks", async (ClaimsPrincipal user, ISender sender, bool includeFinished = false) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();

                return Results.Ok(await sender.Send(new GetDriverTasksQuery(driver.Id, includeFinished)));
            })
            .Produces<IReadOnlyList<DriverTaskDto>>()
            .WithSummary("Sürücüye atanmış işler")
            .WithDescription("Varsayılan olarak yalnızca açık işler döner.");

        // Rota, görev listesinden ayrı bir uçta: alım durakları hiçbir siparişe bağlı
        // olmadığı için (bir depodan çok teslimat) iş listesinde temsil edilemiyorlar.
        group.MapGet("/manifest", async (ClaimsPrincipal user, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();

                return await sender.Send(new GetDriverManifestQuery(driver.Id)) is { } manifest
                    ? Results.Ok(manifest)
                    : Results.NoContent();
            })
            .Produces<DriverManifestDto>()
            .WithSummary("Sürücünün güncel seferi ve sıralı durakları")
            .WithDescription("Yoldaki sefer önceliklidir; sefer yoksa 204 döner.");

        group.MapPost("/tasks/{orderId:guid}/activity", async (
                Guid orderId, ClaimsPrincipal user, DriverActivityBody body, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();
                if (!await IsAssignedAsync(orderId, driver.Id, sender)) return NotAssigned();

                // POD ve konum aynı çağrıda gidiyor: teslimat anında imza, fotoğraf ve
                // koordinat aynı olayın parçası. Ayrı çağrılar, biri düşünce yarım
                // kalmış bir teslim kaydı bırakırdı.
                var proof = body.ProofFileId is null && string.IsNullOrWhiteSpace(body.Remarks)
                    ? null
                    : new ProofInput(body.ProofFileId, body.Remarks, body.ProofData);

                var result = await sender.Send(new UpdateOrderActivityCommand(
                    orderId, body.ActivityCode, proof, body.Longitude, body.Latitude));

                return result switch
                {
                    null => Results.NotFound(),
                    { Success: false } failed => Results.UnprocessableEntity(new { error = failed.Error }),
                    var ok => Results.Ok(ok),
                };
            })
            .Produces<UpdateActivityResult>()
            .WithSummary("İşi bir sonraki adıma taşı")
            .WithDescription("Geçiş, siparişin akışına göre doğrulanır; teslim kanıtı aynı çağrıda gönderilir.");

        // ── Teslim kanıtı ───────────────────────────────────────────────────────
        // Konsolun /int/v1/files ucu çerez kimliğine bağlı; sürücü jetonu oraya
        // giremiyor ve girmemeli de — sürücünün rastgele dosya yükleme yetkisi yok,
        // yalnızca kendi işine kanıt ekleyebiliyor.
        group.MapPost("/tasks/{orderId:guid}/proof", async (
                Guid orderId, ClaimsPrincipal user, IFormFile? file,
                ISender sender, IOptions<FileStorageSettings> storage,
                string kind = "photo", string? remarks = null, CancellationToken ct = default) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();
                if (!await IsAssignedAsync(orderId, driver.Id, sender)) return NotAssigned();

                if (file is null || file.Length == 0)
                    return Results.BadRequest(new { error = "Dosya gerekli ('file' alanı)." });

                if (file.Length > storage.Value.MaxUploadBytes)
                    return Results.BadRequest(new
                    {
                        error = $"Dosya boyutu sınırı {storage.Value.MaxUploadBytes / (1024 * 1024)} MB.",
                    });

                // Tür uzantıdan belirleniyor; istemcinin bildirdiği Content-Type'a güvenmek,
                // yüklenen bir dosyanın uygulamanın alan adı üzerinden script olarak
                // sunulmasına kapı açardı.
                var contentType = UploadContentTypes.Resolve(file.FileName);

                if (contentType is null || !contentType.StartsWith("image/", StringComparison.Ordinal))
                    return Results.BadRequest(new { error = "Teslim kanıtı yalnızca görsel olabilir." });

                await using var stream = file.OpenReadStream();

                var result = await sender.Send(new RecordDriverProofCommand(
                    orderId, stream, file.FileName, contentType, file.Length,
                    kind == "signature" ? "signature" : "photo", remarks), ct);

                return result is null ? Results.NotFound() : Results.Ok(result);
            })
            .DisableAntiforgery()
            .Produces<DriverProofResult>()
            .WithSummary("Teslim kanıtı yükle")
            .WithDescription("multipart/form-data; alan adı 'file', 'kind' = signature | photo.");

        // ── Parça tarama ────────────────────────────────────────────────────────

        group.MapPost("/tasks/{orderId:guid}/scans", async (
                Guid orderId, ClaimsPrincipal user, DriverScanBody body, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();
                if (!await IsAssignedAsync(orderId, driver.Id, sender)) return NotAssigned();

                var result = await sender.Send(new ScanParcelCommand(
                    orderId, body.Barcode, body.ScanType, body.WaypointId, body.Latitude, body.Longitude));

                return result is null ? Results.NotFound() : Results.Ok(result);
            })
            .Produces<ScanResultDto>()
            .WithSummary("Barkod okut");

        group.MapGet("/tasks/{orderId:guid}/scans", async (Guid orderId, ClaimsPrincipal user, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();
                if (!await IsAssignedAsync(orderId, driver.Id, sender)) return NotAssigned();

                return Results.Ok(await sender.Send(new GetParcelScansQuery(orderId)));
            })
            .Produces<IReadOnlyList<ParcelScanDto>>()
            .WithSummary("İşin okutulmuş parçaları");

        // ── Yükleme planı ───────────────────────────────────────────────────────

        group.MapGet("/load-plan", async (ClaimsPrincipal user, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();

                return await sender.Send(new GetDriverLoadPlanQuery(driver.Id)) is { } plan
                    ? Results.Ok(plan)
                    : Results.NoContent();
            })
            .Produces<DriverLoadPlanDto>()
            .WithSummary("Güncel seferin yükleme adımları ve yüklenme durumu")
            .WithDescription("Seferin yükleme planı yoksa 204 döner.");

        // Yalnız sürücünün güncel seferinin planı işaretlenebilir: plan kimliği istemciden
        // gelse de oturumdan bulunan planla aynı olmalı.
        group.MapPost("/load-plan/loaded", async (ClaimsPrincipal user, DriverLoadedBody body, ISender sender) =>
            {
                if (await ResolveAsync(user, sender) is not { } driver) return Forbidden();
                if (driver.MustChangePassword) return PasswordChangeRequired();

                var current = await sender.Send(new GetDriverLoadPlanQuery(driver.Id));
                if (current is null || current.PlanId != body.PlanId) return NotAssigned();

                if (await sender.Send(new SetItemsLoadedCommand(body.PlanId, body.ItemIds, body.Loaded, driver.Name)) is null)
                    return Results.NotFound();

                return Results.Ok(await sender.Send(new GetDriverLoadPlanQuery(driver.Id)));
            })
            .Produces<DriverLoadPlanDto>()
            .WithSummary("Kalemleri yüklendi işaretle ya da işareti geri al");
    }

    /// <summary>
    /// Oturumdaki kullanıcının sürücü kaydı.
    ///
    /// <para>Şirket talebi de aranıyor: kullanıcı hiçbir şirkete üye değilse (ör. üyeliği
    /// konsoldan kaldırıldıysa) kimliği geçerli kalıyor ama kiracı süzgeci kapanıyor —
    /// o oturumla yazılan koli okutması ve teslim kanıtı şirketsiz kaydediliyordu.</para>
    /// </summary>
    private static Task<DriverProfileDto?> ResolveAsync(ClaimsPrincipal user, ISender sender) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
        && !string.IsNullOrEmpty(user.FindFirstValue(ApplicationClaimTypes.CompanyId))
            ? sender.Send(new GetDriverByUserQuery(userId)).AsTask()
            : Task.FromResult<DriverProfileDto?>(null);

    private static async Task<bool> IsAssignedAsync(Guid orderId, Guid driverId, ISender sender) =>
        await sender.Send(new IsOrderAssignedToDriverQuery(orderId, driverId));

    /// <summary>Kullanıcının sürücü kaydı yok — kimliği geçerli ama bu uygulamanın kullanıcısı değil.</summary>
    private static IResult Forbidden() =>
        Results.Json(new { error = "Bu hesap bir sürücüye bağlı değil." }, statusCode: StatusCodes.Status403Forbidden);

    /// <summary>
    /// Hesap hâlâ geçici parolayla açık. Kilit sunucuda: yalnızca uygulamada ekran
    /// göstermek, doğrudan API'ye giden bir istemciye hiçbir engel koymazdı — geçici
    /// parolayı üreten yönetici o parolayı biliyor.
    /// </summary>
    private static IResult PasswordChangeRequired() =>
        Results.Json(
            new { error = "Devam etmek için parolanızı değiştirin.", mustChangePassword = true },
            statusCode: StatusCodes.Status403Forbidden);

    /// <summary>
    /// Atanmamış sipariş için 404 dönülüyor, 403 değil: "yetkin yok" demek, o kimlikte
    /// bir siparişin var olduğunu doğrulamak olurdu.
    /// </summary>
    private static IResult NotAssigned() => Results.NotFound();

    public sealed record DriverPasswordBody(string CurrentPassword, string NewPassword);

    public sealed record DriverStatusBody(string Status);

    public sealed record DriverLoadedBody(Guid PlanId, List<Guid> ItemIds, bool Loaded);

    /// <summary>
    /// Sürücünün gönderdiği mesaj. <b>Yazar alanı yok</b>: sunucu daima <c>Driver</c> yazıyor,
    /// yoksa sürücü operasyon adına mesaj bırakabilirdi.
    /// </summary>
    public sealed record DriverMessageBody(
        string Body, Guid? OrderId = null, double? Latitude = null, double? Longitude = null);

    public sealed record DriverLocationBody(
        double Longitude, double Latitude, double? Heading, double? Speed, double? Altitude);

    public sealed record DriverActivityBody(
        string ActivityCode, double? Longitude, double? Latitude,
        Guid? ProofFileId, string? Remarks, string? ProofData);

    public sealed record DriverScanBody(
        string Barcode, ParcelScanType ScanType, Guid? WaypointId, double? Latitude, double? Longitude);
}
