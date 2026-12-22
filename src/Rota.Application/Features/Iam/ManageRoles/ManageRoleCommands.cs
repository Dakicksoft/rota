using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Identities;

namespace Rota.Application.Features.Iam.ManageRoles;

/// <summary>İşlem sonucu — hata metni kullanıcıya gösterilir.</summary>
public sealed record RoleResult(bool Success, string? Error = null, Guid? RoleId = null)
{
    public static RoleResult Ok(Guid id) => new(true, RoleId: id);
    public static RoleResult Fail(string error) => new(false, error);
}

/// <summary>Yeni rol oluşturur ve izinlerini yazar.</summary>
public sealed record CreateRoleCommand(
    string Name, string DisplayName, string? Description, IReadOnlyList<string> Permissions)
    : IRequest<RoleResult>;

/// <summary>Rolün adını, açıklamasını ve izin kümesini günceller.</summary>
public sealed record UpdateRoleCommand(
    Guid Id, string DisplayName, string? Description, IReadOnlyList<string> Permissions)
    : IRequest<RoleResult>;

/// <summary>Rolü siler. Sistem rolleri ve kullanımdaki roller silinmez.</summary>
public sealed record DeleteRoleCommand(Guid Id) : IRequest<RoleResult>;

internal sealed class CreateRoleHandler(IApplicationDbContext db)
    : IRequestHandler<CreateRoleCommand, RoleResult>
{
    public async ValueTask<RoleResult> Handle(CreateRoleCommand request, CancellationToken ct)
    {
        var slug = RoleRules.Slugify(request.Name);

        if (string.IsNullOrWhiteSpace(slug))
            return RoleResult.Fail("Rol adı gerekli.");

        if (await db.Roles.AnyAsync(r => r.NormalizedName == slug.ToUpperInvariant(), ct))
            return RoleResult.Fail($"'{slug}' adında bir rol zaten var.");

        if (RoleRules.Unknown(request.Permissions) is { } unknown)
            return RoleResult.Fail($"Tanınmayan izin: {unknown}");

        var role = new ApplicationRole(slug)
        {
            NormalizedName = slug.ToUpperInvariant(),
            DisplayName = request.DisplayName.Trim(),
            Description = request.Description?.Trim(),
            // Sistem rolleri yalnızca tohumla gelir; ekrandan oluşturulan rol sistem rolü
            // sayılamaz, yoksa kullanıcı kendi kurduğu rolü silemez hâle gelir.
            IsSystem = false,
        };

        db.Roles.Add(role);
        RoleRules.ReplacePermissions(db, role.Id, request.Permissions);

        await db.SaveChangesAsync(ct);
        return RoleResult.Ok(role.Id);
    }
}

internal sealed class UpdateRoleHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateRoleCommand, RoleResult>
{
    public async ValueTask<RoleResult> Handle(UpdateRoleCommand request, CancellationToken ct)
    {
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == request.Id, ct);
        if (role is null) return RoleResult.Fail("Rol bulunamadı.");

        if (RoleRules.Unknown(request.Permissions) is { } unknown)
            return RoleResult.Fail($"Tanınmayan izin: {unknown}");

        // Yerleşik roller dahil her rolün izinleri düzenlenebilir: her lojistik firmasının
        // departman sınırları farklıdır, hazır kümeler yalnızca başlangıç noktasıdır.
        //
        // Tek istisna sahip rolü. Ondan yetki almak, kullanıcı ve rol yönetimine kimsenin
        // erişemediği bir şirket bırakabilir; o durumdan çıkış ancak veritabanına elle
        // müdahaleyle olur. Sahip rolü kurtarma yoludur, kısıtlanamaz.
        if (role.Name == SystemRoles.Owner && !request.Permissions.Contains(Permissions.All))
            return RoleResult.Fail(
                "Sahip rolü tüm yetkileri taşımak zorunda; aksi hâlde şirket yönetilemez "
                + "duruma düşebilir. Daralttığınız yetkiler için yeni bir rol oluşturun.");

        role.DisplayName = request.DisplayName.Trim();
        role.Description = request.Description?.Trim();

        RoleRules.ReplacePermissions(db, role.Id, request.Permissions);

        await db.SaveChangesAsync(ct);
        return RoleResult.Ok(role.Id);
    }
}

internal sealed class DeleteRoleHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteRoleCommand, RoleResult>
{
    public async ValueTask<RoleResult> Handle(DeleteRoleCommand request, CancellationToken ct)
    {
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == request.Id, ct);
        if (role is null) return RoleResult.Fail("Rol bulunamadı.");

        if (role.IsSystem)
            return RoleResult.Fail("Sistem rolü silinemez.");

        // Kullanımdaki rolü silmek, o kullanıcıları yetkisiz bırakır ve neden yetkisiz
        // kaldıklarını gösteren hiçbir iz kalmaz.
        var inUse = await db.CompanyUsers.AnyAsync(u => u.Role == role.Name, ct);
        if (inUse)
            return RoleResult.Fail("Bu rol kullanıcılara atanmış; önce rollerini değiştirin.");

        var claims = await db.RoleClaims.Where(c => c.RoleId == role.Id).ToListAsync(ct);
        db.RoleClaims.RemoveRange(claims);
        db.Roles.Remove(role);

        await db.SaveChangesAsync(ct);
        return RoleResult.Ok(role.Id);
    }
}

/// <summary>Rol komutlarının paylaştığı kurallar.</summary>
internal static class RoleRules
{
    /// <summary>
    /// Rol adı slug'a çevrilir: izinler ve <c>CompanyUser.Role</c> bu adla eşleşiyor,
    /// boşluklu ya da büyük harfli bir ad eşleşmeyi sessizce bozar.
    /// </summary>
    public static string Slugify(string name)
    {
        var lowered = name.Trim().ToLowerInvariant()
            .Replace('ı', 'i').Replace('ğ', 'g').Replace('ü', 'u')
            .Replace('ş', 's').Replace('ö', 'o').Replace('ç', 'c');

        var slug = new string(lowered
            .Select(c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray());

        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        return slug.Trim('-');
    }

    /// <summary>
    /// Katalogda karşılığı olmayan ilk izin; hepsi tanınıyorsa <c>null</c>.
    ///
    /// <para>Joker izinler (<c>ledger:*:*</c>) katalogda birebir bulunmaz — katalog somut
    /// izinleri listeler, joker ise yetkilendirme anında eşleşen bir <i>desendir</i>.
    /// Yalnızca birebir arasaydık hazır rollerin çoğu kaydedilemezdi: muhasebeci rolünü
    /// ekranda açıp kaydetmek "tanınmayan izin: ledger:*:*" ile reddedilirdi.</para>
    /// </summary>
    public static string? Unknown(IReadOnlyList<string> permissions)
    {
        var known = Permissions.Catalog.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var services = Permissions.Catalog.Select(p => p.Service).ToHashSet(StringComparer.Ordinal);

        return permissions.FirstOrDefault(p => !known.Contains(p) && !IsWildcard(p, services));
    }

    /// <summary>
    /// <c>servis:*:*</c> ya da <c>servis:eylem:*</c> gibi bir desen mi? Servis adı
    /// katalogda geçmiyorsa desen de tanınmaz — yazım hatası sessizce yetkisiz bir rol
    /// üretmemeli.
    /// </summary>
    private static bool IsWildcard(string permission, HashSet<string> services)
    {
        var parts = permission.Split(':');
        if (parts.Length != 3 || !parts.Contains("*")) return false;

        return parts[0] == "*" || services.Contains(parts[0]);
    }


    public static void ReplacePermissions(
        IApplicationDbContext db, Guid roleId, IReadOnlyList<string> permissions)
    {
        var existing = db.RoleClaims
            .Where(c => c.RoleId == roleId && c.ClaimType == Permissions.ClaimType)
            .ToList();

        db.RoleClaims.RemoveRange(existing);

        db.RoleClaims.AddRange(permissions.Distinct(StringComparer.Ordinal).Select(name =>
            new ApplicationRoleClaim
            {
                RoleId = roleId,
                ClaimType = Permissions.ClaimType,
                ClaimValue = name,
            }));
    }
}
