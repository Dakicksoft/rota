using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Contacts;
using Rota.Application.Features.Contacts.CreateContact;
using Rota.Application.Features.Contacts.DeleteContact;
using Rota.Application.Features.Contacts.GetContact;
using Rota.Application.Features.Contacts.GetContacts;
using Rota.Application.Features.Contacts.SetContactStatus;
using Rota.Application.Features.Contacts.UpdateContact;

namespace Rota.Api.Endpoints;

/// <summary>Kişi/müşteri uçları (konsol). Müşteriler <c>?type=customer</c> ile filtrelenir.</summary>
public sealed class ContactsEndpointRegistrar : IEndpointRegistrar
{
    /// <summary>Kimlik yoldan geldiği için gövdede yok.</summary>
    public sealed record UpdateContactRequest(
        string Name, string? Title = null, string? Email = null, string? Phone = null,
        Guid? PlaceId = null, string? Notes = null);

    public sealed record ContactStatusRequest(string Status);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/contacts").WithTags("contacts").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, string? type = null, string? search = null) =>
                TypedResults.Ok(await sender.Send(new GetContactsQuery(page, pageSize, type, search))))
            .RequireAuthorization(Permissions.FleetOpsListContact)
            .Produces<PaginatedResult<ContactDto>>()
            .WithSummary("Kişileri listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetContactQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewContact)
            .Produces<ContactDto>()
            .WithSummary("Kişi detayı");

        group.MapPost("/", async (CreateContactCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.FleetOpsCreateContact)
            .WithSummary("Kişi oluştur");

        group.MapPut("/{id:guid}", async (Guid id, UpdateContactRequest body, ISender sender) =>
                await sender.Send(new UpdateContactCommand(
                        id, body.Name, body.Title, body.Email, body.Phone, body.PlaceId, body.Notes))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateContact)
            .WithSummary("Kişi künyesini güncelle")
            .WithDescription("Tip, vergi kimliği ve cari risk ayarlarının kendi uçları var.");

        group.MapPost("/{id:guid}/status", async (Guid id, ContactStatusRequest body, ISender sender) =>
                await sender.Send(new SetContactStatusCommand(id, body.Status))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateContact)
            .WithSummary("Kişiyi pasife al / yeniden aç")
            .WithDescription("status=active | inactive");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new DeleteContactCommand(id));

                if (!result.Found) return Results.NotFound();

                // 409: kayıt duruyor, engelleyen şey kişinin ticari geçmişi.
                return result.Deleted
                    ? Results.NoContent()
                    : Results.Conflict(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsDeleteContact)
            .WithSummary("Kişi sil")
            .WithDescription("Siparişi, faturası, teklifi ya da portal hesabı olan kişi silinmez — 409 döner, pasife alın.");

        // ── Storefront giriş hesabı ─────────────────────────────────────────────
        // Müşterinin vitrine giriş yapabilmesi için hesap açma/yönetme. Parola değerleri
        // yalnızca üretildikleri yanıtta bir kez döner; hiçbir yerde saklanmaz.

        group.MapGet("/{id:guid}/account", async (Guid id, ICustomerAuthService auth, CancellationToken ct) =>
                await auth.GetStatusByContactAsync(id, ct) is { } status
                    ? Results.Ok(status) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewContact)
            .Produces<CustomerAccountStatus>()
            .WithSummary("Müşterinin giriş hesabı durumu");

        group.MapPost("/{id:guid}/account", async (
                Guid id, CreateCustomerAccountRequest? request,
                ICustomerAuthService auth, CancellationToken ct) =>
            {
                var result = await auth.CreateAccountForContactAsync(id, request?.Email, request?.Password, ct);
                return result.Succeeded
                    ? Results.Ok(new { accountId = result.CustomerAccountId, email = result.Email, password = result.Token })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsUpdateContact)
            .WithSummary("Müşteriye giriş hesabı aç (geçici parola döner)");

        group.MapPost("/accounts/{accountId:guid}/reset-password", async (
                Guid accountId, ResetCustomerPasswordRequest? request,
                ICustomerAuthService auth, CancellationToken ct) =>
            {
                var result = await auth.SetPasswordAsync(accountId, request?.Password, ct);
                return result.Succeeded
                    ? Results.Ok(new { email = result.Email, password = result.Token })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsUpdateContact)
            .WithSummary("Müşteri parolasını sıfırla (tüm oturumları düşürür)");

        group.MapPut("/accounts/{accountId:guid}/active", async (
                Guid accountId, [AsParameters] SetActiveArgs args,
                ICustomerAuthService auth, CancellationToken ct) =>
                await auth.SetActiveAsync(accountId, args.IsActive, ct)
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateContact)
            .WithSummary("Müşteri hesabını etkinleştir/askıya al");

        group.MapPost("/accounts/{accountId:guid}/unlock", async (
                Guid accountId, ICustomerAuthService auth, CancellationToken ct) =>
                await auth.ClearLockoutAsync(accountId, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateContact)
            .WithSummary("Hatalı deneme kilidini kaldır");

        group.MapPost("/accounts/{accountId:guid}/revoke-sessions", async (
                Guid accountId, ICustomerAuthService auth, CancellationToken ct) =>
                Results.Ok(new { revoked = await auth.RevokeAllSessionsAsync(accountId, ct) }))
            .RequireAuthorization(Permissions.FleetOpsUpdateContact)
            .WithSummary("Müşterinin tüm oturumlarını kapat");
    }

    public sealed record CreateCustomerAccountRequest(string? Email, string? Password);
    public sealed record ResetCustomerPasswordRequest(string? Password);
    public sealed record SetActiveArgs(bool IsActive);
}
