using System.Security.Claims;
using CleanArchitecture.Blazor.Infrastructure.Extensions;
using Mediator;
using Microsoft.Extensions.Options;
using Rota.Api.Authentication;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Features.Orders;
using Rota.Application.Features.Orders.GetOrders;
using Rota.Application.Features.Orders.Proofs;
using Rota.Application.Features.Portal;
using Rota.Infrastructure.EInvoice;

namespace Rota.Api.Endpoints;

public sealed record PortalLoginRequest(string Email, string Password);
public sealed record PortalChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record PortalForgotPasswordRequest(string Email);

/// <summary>Portaldan gönderilen taşıma talebi. Müşteri kimliği gövdede YOK — oturumdan geliyor.</summary>
public sealed record CreateRequestBody(
    string PickupAddress, string DropoffAddress, string CargoDescription,
    string? PickupContact, string? DropoffContact, DateTime? RequestedPickupAt,
    double? WeightKg, int? PieceCount, string? Notes);

/// <summary>Portala dönen oturum bilgisi. Parola özeti ya da jeton özeti asla yer almaz.</summary>
public sealed record PortalSessionResponse(
    string Token, DateTime ExpiresAt, Guid CustomerId, string Name, string Email, bool EmailVerified);

/// <summary>Giriş yapmış müşterinin profili ve hangi şirketin portalında olduğu.</summary>
public sealed record PortalProfileResponse(
    Guid CustomerId, string Name, string Email, bool EmailVerified, string CompanyName);

/// <summary>
/// Kurumsal müşteri portalının kimlik uçları (<c>/portal/v1/auth/*</c>).
///
/// <para>Tüm uçlar portal anahtarı ister (<c>Authorization: Bearer portal_...</c>) — hangi
/// şirketin portalı olduğu oradan gelir. Giriş sonrası dönen jeton sonraki isteklerde
/// <c>Customer-Token</c> başlığıyla gönderilir.</para>
///
/// <para><b>Vitrinden ayrı olmasının sebebi:</b> portal mağazaya değil şirkete bağlı ve
/// jetonlar da ayrık — vitrinde alınmış bir oturumla sevkiyat ve fatura verisine
/// ulaşılamaz.</para>
///
/// <para><b>Kayıt ucu yok, bilerek.</b> Kurumsal müşteri kendi kendine hesap açmıyor;
/// hesabı taşıyıcı şirket, kişi kartından (<c>Contact</c>) açıyor. Self-servis kayıt
/// olsaydı herhangi biri portala girip müşteri gibi görünebilirdi.</para>
/// </summary>
public sealed class PortalAuthEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/portal/v1/auth")
            .WithTags("portal-auth")
            .RequireRateLimiting("auth")
            .RequireAuthorization(policy => policy
                .AddAuthenticationSchemes(PortalAuthDefaults.Scheme)
                .RequireAuthenticatedUser());

        group.MapPost("/login", async (
                PortalLoginRequest request, ClaimsPrincipal user, HttpContext http,
                ICustomerAuthService auth, CancellationToken ct) =>
            {
                if (CompanyId(user) is not { } companyId) return Results.Unauthorized();

                var result = await auth.LoginToPortalAsync(
                    companyId, request.Email, request.Password,
                    UserAgent(http), ClientIp(http), ct);

                return result.Succeeded
                    ? Results.Ok(new PortalSessionResponse(
                        result.Token!, result.ExpiresAt!.Value, result.ContactId!.Value,
                        result.Name ?? "", result.Email!, result.EmailVerified))
                    : Results.Json(new { error = result.Error }, statusCode: StatusCodes.Status401Unauthorized);
            })
            .Produces<PortalSessionResponse>()
            .WithSummary("Kurumsal müşteri girişi");

        group.MapPost("/logout", async (HttpContext http, ICustomerAuthService auth, CancellationToken ct) =>
            {
                var token = http.Request.Headers[PortalAuthDefaults.CustomerTokenHeader].ToString();
                await auth.LogoutAsync(token, ct);
                return Results.NoContent();
            })
            .WithSummary("Çıkış — oturum jetonunu iptal eder");

        group.MapGet("/me", (ClaimsPrincipal user) =>
                CustomerId(user) is { } contactId
                    ? Results.Ok(new PortalProfileResponse(
                        contactId,
                        user.FindFirstValue(PortalAuthDefaults.CustomerNameClaim) ?? "",
                        user.FindFirstValue(ClaimTypes.Email) ?? "",
                        user.FindFirstValue(PortalAuthDefaults.CustomerEmailVerifiedClaim) == "true",
                        user.FindFirstValue(ClaimTypes.Name) ?? ""))
                    : Results.Unauthorized())
            .Produces<PortalProfileResponse>()
            .WithSummary("Giriş yapmış müşterinin profili");

        // Müşterinin kendi sevkiyatları. Kapsam sunucuda belirleniyor: müşteri kimliği
        // istekten değil oturumdan geliyor, dolayısıyla başkasının siparişleri istenemez.
        group.MapGet("/shipments", async (ClaimsPrincipal user, ISender sender,
                int page = 1, int pageSize = 20) =>
            {
                if (CustomerId(user) is not { } contactId) return Results.Unauthorized();

                return Results.Ok(await sender.Send(new GetOrdersQuery(
                    page, Math.Clamp(pageSize, 1, 100), CustomerId: contactId)));
            })
            .Produces<PaginatedResult<OrderDto>>()
            .WithSummary("Müşterinin kendi sevkiyatları");

        // Tek sevkiyatın detayı. Sahiplik sorguda doğrulanıyor: başkasının siparişinin
        // kimliğini yazan biri 404 alıyor, "yetkiniz yok" değil — ikincisi, o siparişin
        // var olduğunu doğrulamak demekti.
        group.MapGet("/shipments/{id:guid}", async (
                Guid id, ClaimsPrincipal user, ISender sender) =>
            {
                if (CustomerId(user) is not { } contactId) return Results.Unauthorized();

                return await sender.Send(new GetPortalShipmentQuery(id, contactId)) is { } shipment
                    ? Results.Ok(shipment)
                    : Results.NotFound();
            })
            .Produces<PortalShipmentDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Sevkiyat detayı — duraklar, zaman çizelgesi, koliler");

        // ── Belgeler ─────────────────────────────────────────────────────────
        group.MapGet("/invoices", async (ClaimsPrincipal user, ISender sender) =>
            {
                if (CustomerId(user) is not { } contactId) return Results.Unauthorized();

                return Results.Ok(await sender.Send(new GetPortalInvoicesQuery(contactId)));
            })
            .Produces<IReadOnlyList<PortalInvoiceDto>>()
            .WithSummary("Müşterinin kendi faturaları");

        group.MapGet("/invoices/{id:guid}/pdf", async (
                Guid id, ClaimsPrincipal user, ISender sender) =>
            {
                if (CustomerId(user) is not { } contactId) return Results.Unauthorized();

                return await sender.Send(new GetPortalInvoicePdfQuery(id, contactId)) is { } pdf
                    ? Results.File(pdf, "application/pdf", $"fatura-{id}.pdf")
                    : Results.NotFound();
            })
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Fatura PDF'i");

        group.MapGet("/shipments/{id:guid}/proofs", async (
                Guid id, ClaimsPrincipal user, ISender sender) =>
            {
                if (CustomerId(user) is not { } contactId) return Results.Unauthorized();

                return Results.Ok(await sender.Send(new GetPortalProofsQuery(id, contactId)));
            })
            .Produces<IReadOnlyList<PortalProofDto>>()
            .WithSummary("Sevkiyatın teslim kanıtları");

        // Kanıt belgesi müşteriye de veriliyor: teslimatın yapıldığını gösteren kâğıt, en
        // çok da onun elinde bulunmalı — muhasebesine, sigortasına ya da uyuşmazlıkta
        // avukatına verdiği şey bu. Belge konsolunkiyle aynı yerden kuruluyor; iki tarafın
        // elindeki çıktının farklı olması, belgenin bütün değerini götürürdü.
        group.MapGet("/shipments/{id:guid}/proofs/pdf", async (
                Guid id, ClaimsPrincipal user, ISender sender, IDocumentPdfService pdf,
                IOptions<EInvoiceSettings> company, ICompanyClock clock, CancellationToken ct) =>
            {
                if (CustomerId(user) is not { } contactId) return Results.Unauthorized();

                var pack = await sender.Send(new GetPortalProofPackQuery(id, contactId), ct);
                if (pack is null) return Results.NotFound();

                var document = ProofDocument.From(pack, DocumentIssuers.From(company.Value), clock);

                return Results.File(
                    pdf.RenderProofOfDelivery(document), "application/pdf",
                    $"teslim-kaniti-{pack.OrderNumber}.pdf");
            })
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Teslim kanıtı belgesi (PDF)");

        // Dosya indirme konsolun /int/v1/files ucundan geçmiyor: orası files:list:file
        // izni istiyor ve kimliği konsol kullanıcısından alıyor. Müşteri oradan geçseydi
        // şirketin bütün dosyalarına erişirdi; burada erişim tek bir kanıt dosyasıyla
        // sınırlı ve zincir müşteri → sipariş → kanıt → dosya olarak doğrulanıyor.
        group.MapGet("/proofs/{id:guid}/download", async (
                Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            {
                if (CustomerId(user) is not { } contactId) return Results.Unauthorized();

                var download = await sender.Send(new GetPortalProofFileQuery(id, contactId), ct);

                return download is null
                    ? Results.NotFound()
                    : Results.File(download.Stream, download.ContentType, download.FileName);
            })
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Teslim kanıtı dosyasını indir");

        // ── Taşıma talepleri ─────────────────────────────────────────────────
        group.MapPost("/requests", async (
                CreateRequestBody body, ClaimsPrincipal user, ISender sender) =>
            {
                if (CustomerId(user) is not { } contactId) return Results.Unauthorized();

                // Müşteri kimliği gövdeden değil oturumdan: gövdede olsaydı müşteri
                // başkasının adına talep açabilirdi.
                var id = await sender.Send(new CreateShipmentRequestCommand(
                    contactId, body.PickupAddress, body.DropoffAddress, body.CargoDescription,
                    body.PickupContact, body.DropoffContact, body.RequestedPickupAt,
                    body.WeightKg, body.PieceCount, body.Notes));

                return Results.Ok(new { id });
            })
            .ProducesValidationProblem()
            .WithSummary("Taşıma talebi gönder");

        group.MapGet("/requests", async (ClaimsPrincipal user, ISender sender) =>
            {
                if (CustomerId(user) is not { } contactId) return Results.Unauthorized();

                return Results.Ok(await sender.Send(new GetMyShipmentRequestsQuery(contactId)));
            })
            .Produces<IReadOnlyList<ShipmentRequestDto>>()
            .WithSummary("Müşterinin kendi talepleri");

        group.MapPost("/requests/{id:guid}/cancel", async (
                Guid id, ClaimsPrincipal user, ISender sender) =>
            {
                if (CustomerId(user) is not { } contactId) return Results.Unauthorized();

                return await sender.Send(new CancelShipmentRequestCommand(id, contactId))
                    ? Results.NoContent()
                    : Results.NotFound();
            })
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Talebi geri çek");

        group.MapPost("/change-password", async (
                PortalChangePasswordRequest request, ClaimsPrincipal user,
                ICustomerAuthService auth, CancellationToken ct) =>
            {
                if (AccountId(user) is not { } accountId) return Results.Unauthorized();

                var result = await auth.ChangePasswordAsync(
                    accountId, request.CurrentPassword, request.NewPassword, ct);

                return result.Succeeded
                    ? Results.NoContent()
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .WithSummary("Parola değiştir");

        group.MapPost("/forgot-password", async (
                PortalForgotPasswordRequest request, ClaimsPrincipal user,
                ICustomerAuthService auth, CancellationToken ct) =>
            {
                if (CompanyId(user) is not { } companyId) return Results.Unauthorized();

                await auth.RequestPasswordResetAsync(companyId, request.Email, ct);

                // Yanıt her durumda aynı: hesabın var olup olmadığını söylemek, portalı
                // müşteri listesi taramak için kullanılabilir hâle getirirdi.
                return Results.NoContent();
            })
            .WithSummary("Parola sıfırlama bağlantısı iste");
    }

    private static Guid? CompanyId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ApplicationClaimTypes.CompanyId), out var id) ? id : null;

    private static Guid? CustomerId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(PortalAuthDefaults.CustomerIdClaim), out var id) ? id : null;

    private static Guid? AccountId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(PortalAuthDefaults.CustomerAccountIdClaim), out var id) ? id : null;

    private static string? UserAgent(HttpContext http) =>
        http.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;

    private static string? ClientIp(HttpContext http) =>
        http.Connection.RemoteIpAddress?.ToString();
}
