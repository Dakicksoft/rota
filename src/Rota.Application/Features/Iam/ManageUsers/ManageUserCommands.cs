using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.Iam.ManageUsers;

/// <summary>Şirketteki bir kullanıcı ve rolü.</summary>
public sealed record CompanyUserDto(
    Guid UserId, string Email, string FullName, string Role, string RoleLabel,
    bool IsActive, bool IsDefault, DateTime? Created);

/// <summary>Bekleyen davet.</summary>
public sealed record InviteDto(
    Guid Id, string Email, string Role, string RoleLabel, string Status,
    DateTime ExpiresAt, bool IsExpired);

public sealed record UserResult(bool Success, string? Error = null)
{
    public static readonly UserResult Ok = new(true);
    public static UserResult Fail(string error) => new(false, error);
}

public sealed record GetCompanyUsersQuery : IRequest<IReadOnlyList<CompanyUserDto>>;

public sealed record GetInvitesQuery : IRequest<IReadOnlyList<InviteDto>>;

/// <summary>
/// Kullanıcıyı e-posta ile davet eder. <b>Parola belirlenmez</b> — davet kodunu kullanan
/// kişi kendi parolasını kurar. Yönetici parolası bilen taraf olmamalı.
/// </summary>
public sealed record InviteUserCommand(string Email, string Role) : IRequest<UserResult>;

public sealed record RevokeInviteCommand(Guid Id) : IRequest<UserResult>;

public sealed record ChangeUserRoleCommand(Guid UserId, string Role) : IRequest<UserResult>;

/// <summary>Kullanıcıyı şirketten çıkarır; hesap silinmez, başka şirketlerde durabilir.</summary>
public sealed record RemoveUserCommand(Guid UserId) : IRequest<UserResult>;

public sealed record SetUserActiveCommand(Guid UserId, bool IsActive) : IRequest<UserResult>;

// ── Sorgular ─────────────────────────────────────────────────────────────────

internal sealed class GetCompanyUsersHandler(IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<GetCompanyUsersQuery, IReadOnlyList<CompanyUserDto>>
{
    public async ValueTask<IReadOnlyList<CompanyUserDto>> Handle(
        GetCompanyUsersQuery request, CancellationToken ct)
    {
        var companyId = currentUser.CompanyId;
        if (companyId is null) return [];

        var memberships = await db.CompanyUsers.AsNoTracking()
            .Where(m => m.CompanyId == companyId)
            .ToListAsync(ct);

        var userIds = memberships.Select(m => m.UserId).ToList();

        var users = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email, u.FirstName, u.LastName, u.IsActive, u.Created })
            .ToListAsync(ct);

        var labels = await UserRules.RoleLabelsAsync(db, ct);

        return memberships
            .Join(users, m => m.UserId, u => u.Id, (m, u) => new CompanyUserDto(
                u.Id, u.Email ?? "", $"{u.FirstName} {u.LastName}".Trim(), m.Role,
                labels.GetValueOrDefault(m.Role, m.Role), u.IsActive, m.IsDefault, u.Created))
            .OrderBy(u => u.FullName)
            .ToList();
    }
}

internal sealed class GetInvitesHandler(IApplicationDbContext db)
    : IRequestHandler<GetInvitesQuery, IReadOnlyList<InviteDto>>
{
    public async ValueTask<IReadOnlyList<InviteDto>> Handle(GetInvitesQuery request, CancellationToken ct)
    {
        var invites = await db.Invites.AsNoTracking()
            .OrderByDescending(i => i.Created)
            .ToListAsync(ct);

        var labels = await UserRules.RoleLabelsAsync(db, ct);

        return invites
            .Select(i => new InviteDto(
                i.Id, i.Email, i.Role, labels.GetValueOrDefault(i.Role, i.Role),
                i.Status.ToString(), i.ExpiresAt, i.IsExpired))
            .ToList();
    }
}

// ── Komutlar ─────────────────────────────────────────────────────────────────

internal sealed class InviteUserHandler(
    IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<InviteUserCommand, UserResult>
{
    public async ValueTask<UserResult> Handle(InviteUserCommand request, CancellationToken ct)
    {
        var companyId = currentUser.CompanyId;
        if (companyId is null) return UserResult.Fail("Aktif şirket bulunamadı.");

        var email = request.Email.Trim().ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            return UserResult.Fail("Geçerli bir e-posta adresi girin.");

        if (!await UserRules.RoleExistsAsync(db, request.Role, ct))
            return UserResult.Fail("Rol bulunamadı.");

        // Zaten üyeyse davet anlamsız; kullanıcı listede duruyor, rolü oradan değişir.
        var existingUserId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).FirstOrDefaultAsync(ct);

        if (existingUserId != Guid.Empty &&
            await db.CompanyUsers.AnyAsync(m => m.CompanyId == companyId && m.UserId == existingUserId, ct))
            return UserResult.Fail("Bu kişi zaten şirketin kullanıcısı.");

        if (await db.Invites.AnyAsync(i => i.Email == email && i.Status == InviteStatus.Pending, ct))
            return UserResult.Fail("Bu adrese bekleyen bir davet zaten var.");

        var invite = Invite.Create(email, request.Role);
        invite.CompanyId = companyId.Value;

        db.Invites.Add(invite);
        await db.SaveChangesAsync(ct);

        return UserResult.Ok;
    }
}

internal sealed class RevokeInviteHandler(IApplicationDbContext db)
    : IRequestHandler<RevokeInviteCommand, UserResult>
{
    public async ValueTask<UserResult> Handle(RevokeInviteCommand request, CancellationToken ct)
    {
        var invite = await db.Invites.FirstOrDefaultAsync(i => i.Id == request.Id, ct);
        if (invite is null) return UserResult.Fail("Davet bulunamadı.");

        if (invite.Status != InviteStatus.Pending)
            return UserResult.Fail("Yalnızca bekleyen davet geri alınabilir.");

        invite.Revoke();
        await db.SaveChangesAsync(ct);

        return UserResult.Ok;
    }
}

internal sealed class ChangeUserRoleHandler(
    IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<ChangeUserRoleCommand, UserResult>
{
    public async ValueTask<UserResult> Handle(ChangeUserRoleCommand request, CancellationToken ct)
    {
        var companyId = currentUser.CompanyId;
        if (companyId is null) return UserResult.Fail("Aktif şirket bulunamadı.");

        var membership = await db.CompanyUsers
            .FirstOrDefaultAsync(m => m.CompanyId == companyId && m.UserId == request.UserId, ct);

        if (membership is null) return UserResult.Fail("Kullanıcı bu şirkette bulunamadı.");

        if (!await UserRules.RoleExistsAsync(db, request.Role, ct))
            return UserResult.Fail("Rol bulunamadı.");

        if (await UserRules.WouldLeaveNoOwnerAsync(db, companyId.Value, request.UserId, request.Role, ct))
            return UserResult.Fail(
                "Şirkette en az bir sahip kalmalı. Önce başka birini sahip yapın.");

        membership.ChangeRole(request.Role);
        await db.SaveChangesAsync(ct);

        return UserResult.Ok;
    }
}

internal sealed class RemoveUserHandler(
    IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<RemoveUserCommand, UserResult>
{
    public async ValueTask<UserResult> Handle(RemoveUserCommand request, CancellationToken ct)
    {
        var companyId = currentUser.CompanyId;
        if (companyId is null) return UserResult.Fail("Aktif şirket bulunamadı.");

        if (request.UserId == currentUser.UserId)
            return UserResult.Fail("Kendinizi şirketten çıkaramazsınız.");

        var membership = await db.CompanyUsers
            .FirstOrDefaultAsync(m => m.CompanyId == companyId && m.UserId == request.UserId, ct);

        if (membership is null) return UserResult.Fail("Kullanıcı bu şirkette bulunamadı.");

        if (await UserRules.WouldLeaveNoOwnerAsync(db, companyId.Value, request.UserId, null, ct))
            return UserResult.Fail("Şirkette en az bir sahip kalmalı.");

        // Yalnızca üyelik silinir: kullanıcı hesabı başka şirketlerde de olabilir ve
        // hesabı silmek geçmiş kayıtlardaki "kim yaptı" izini kopartır.
        db.CompanyUsers.Remove(membership);

        // Şirket ve izin talepleri giriş anında principal'a basılıyor; üyelik satırını
        // silmek kullanıcının elindeki oturumu değiştirmiyor. Damga tazelenmezse
        // çıkarılan kişi, oturumu açıkken şirketin verisine tam yetkiyle erişmeye devam
        // ederdi — çıkarma işlemi tam da bunu engellemek için yapılıyor.
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == request.UserId, ct);
        user?.InvalidateSessions();

        await db.SaveChangesAsync(ct);

        return UserResult.Ok;
    }
}

internal sealed class SetUserActiveHandler(
    IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<SetUserActiveCommand, UserResult>
{
    public async ValueTask<UserResult> Handle(SetUserActiveCommand request, CancellationToken ct)
    {
        var companyId = currentUser.CompanyId;
        if (companyId is null) return UserResult.Fail("Aktif şirket bulunamadı.");

        if (request.UserId == currentUser.UserId && !request.IsActive)
            return UserResult.Fail("Kendi hesabınızı pasife alamazsınız.");

        var isMember = await db.CompanyUsers
            .AnyAsync(m => m.CompanyId == companyId && m.UserId == request.UserId, ct);

        if (!isMember) return UserResult.Fail("Kullanıcı bu şirkette bulunamadı.");

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == request.UserId, ct);
        if (user is null) return UserResult.Fail("Kullanıcı bulunamadı.");

        if (request.IsActive) user.Activate(); else user.Deactivate();
        await db.SaveChangesAsync(ct);

        return UserResult.Ok;
    }
}

internal static class UserRules
{
    public static async Task<Dictionary<string, string>> RoleLabelsAsync(
        IApplicationDbContext db, CancellationToken ct) =>
        await db.Roles.AsNoTracking()
            .Where(r => r.Name != null)
            .ToDictionaryAsync(r => r.Name!, r => r.DisplayName ?? r.Name!, ct);

    public static Task<bool> RoleExistsAsync(IApplicationDbContext db, string role, CancellationToken ct) =>
        db.Roles.AnyAsync(r => r.Name == role, ct);

    /// <summary>
    /// Bu değişiklik şirketi sahipsiz bırakır mı? Sahipsiz şirket, kullanıcı ve rol
    /// yönetimine kimsenin erişemediği bir şirket demektir — kurtarması elle müdahale
    /// gerektirir.
    /// </summary>
    public static async Task<bool> WouldLeaveNoOwnerAsync(
        IApplicationDbContext db, Guid companyId, Guid userId, string? newRole, CancellationToken ct)
    {
        var owners = await db.CompanyUsers
            .Where(m => m.CompanyId == companyId && m.Role == SystemRoles.Owner)
            .Select(m => m.UserId)
            .ToListAsync(ct);

        if (!owners.Contains(userId)) return false;      // zaten sahip değil
        if (newRole == SystemRoles.Owner) return false;  // sahipliği sürüyor

        return owners.Count <= 1;
    }
}
