using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Iam.GetMyPermissions;
using Rota.Application.Features.Iam.GetPermissions;
using Rota.Application.Features.Iam.GetRoles;
using Rota.Application.Features.Iam.ManageRoles;
using Rota.Application.Features.Iam.ManageUsers;

namespace Rota.Api.Endpoints;

/// <summary>
/// IAM (RBAC) uçları — konsol için roller, izin kataloğu ve "izinlerim". Yetki kontrolü
/// <c>.RequireAuthorization(Permissions.Xxx)</c> ile joker izin modeline (Faz 1c) bağlanır.
/// </summary>
public sealed class IamEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/iam").WithTags("iam").RequireAuthorization();

        group.MapGet("/permissions/mine", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetMyPermissionsQuery())))
            .Produces<IReadOnlyList<string>>()
            .WithSummary("Etkin izinlerim")
            .WithDescription("Giriş yapan kullanıcının aktif şirketteki etkin izinlerini döner (UI yetki kapıları).");

        group.MapGet("/roles", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetRolesQuery())))
            .RequireAuthorization(Permissions.IamListRole)
            .Produces<IReadOnlyList<RoleDto>>()
            .WithSummary("Rolleri listele")
            .WithDescription("Aktif şirketin rollerini izinleriyle birlikte döner.");

        group.MapGet("/permissions", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetPermissionsQuery())))
            .RequireAuthorization(Permissions.IamListPermission)
            .Produces<IReadOnlyList<PermissionDto>>()
            .WithSummary("İzin kataloğunu listele")
            .WithDescription("Global izin kataloğunu döner (rol tasarımı için).");

        // ── Rol yönetimi ────────────────────────────────────────────────────

        group.MapPost("/roles", async (RoleBody body, ISender sender) =>
                Respond(await sender.Send(new CreateRoleCommand(
                    body.Name, body.DisplayName, body.Description, body.Permissions))))
            .RequireAuthorization(Permissions.IamManageRole)
            .WithSummary("Rol oluştur");

        group.MapPut("/roles/{id:guid}", async (Guid id, RoleBody body, ISender sender) =>
                Respond(await sender.Send(new UpdateRoleCommand(
                    id, body.DisplayName, body.Description, body.Permissions))))
            .RequireAuthorization(Permissions.IamManageRole)
            .WithSummary("Rolü ve izinlerini güncelle");

        group.MapDelete("/roles/{id:guid}", async (Guid id, ISender sender) =>
                Respond(await sender.Send(new DeleteRoleCommand(id))))
            .RequireAuthorization(Permissions.IamManageRole)
            .WithSummary("Rolü sil");

        // ── Kullanıcı yönetimi ──────────────────────────────────────────────

        group.MapGet("/users", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetCompanyUsersQuery())))
            .RequireAuthorization(Permissions.IamListUser)
            .Produces<IReadOnlyList<CompanyUserDto>>()
            .WithSummary("Şirket kullanıcılarını listele");

        group.MapGet("/invites", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetInvitesQuery())))
            .RequireAuthorization(Permissions.IamListUser)
            .Produces<IReadOnlyList<InviteDto>>()
            .WithSummary("Davetleri listele");

        group.MapPost("/invites", async (InviteBody body, ISender sender) =>
                Respond(await sender.Send(new InviteUserCommand(body.Email, body.Role))))
            .RequireAuthorization(Permissions.IamManageUser)
            .WithSummary("Kullanıcı davet et")
            .WithDescription("Parola belirlenmez; davet edilen kişi kendi parolasını kurar.");

        group.MapDelete("/invites/{id:guid}", async (Guid id, ISender sender) =>
                Respond(await sender.Send(new RevokeInviteCommand(id))))
            .RequireAuthorization(Permissions.IamManageUser)
            .WithSummary("Daveti geri al");

        group.MapPut("/users/{id:guid}/role", async (Guid id, RoleAssignmentBody body, ISender sender) =>
                Respond(await sender.Send(new ChangeUserRoleCommand(id, body.Role))))
            .RequireAuthorization(Permissions.IamManageUser)
            .WithSummary("Kullanıcının rolünü değiştir");

        group.MapPut("/users/{id:guid}/active", async (Guid id, ActiveBody body, ISender sender) =>
                Respond(await sender.Send(new SetUserActiveCommand(id, body.IsActive))))
            .RequireAuthorization(Permissions.IamManageUser)
            .WithSummary("Kullanıcıyı etkinleştir / pasife al");

        group.MapDelete("/users/{id:guid}", async (Guid id, ISender sender) =>
                Respond(await sender.Send(new RemoveUserCommand(id))))
            .RequireAuthorization(Permissions.IamManageUser)
            .WithSummary("Kullanıcıyı şirketten çıkar")
            .WithDescription("Hesap silinmez; yalnızca bu şirketteki üyeliği kaldırılır.");
    }

    private static IResult Respond(RoleResult result) =>
        result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });

    private static IResult Respond(UserResult result) =>
        result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });

    public sealed record RoleBody(
        string Name, string DisplayName, string? Description, List<string> Permissions);

    public sealed record InviteBody(string Email, string Role);

    public sealed record RoleAssignmentBody(string Role);

    public sealed record ActiveBody(bool IsActive);
}
