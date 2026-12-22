using System.Security.Claims;
using CleanArchitecture.Blazor.Infrastructure.Extensions;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Identities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Rota.Api.Identity;

/// <summary>
/// Kullanıcı giriş yaptığında kimliğe (a) <b>CompanyId</b> ve (b) aktif şirketteki rolünün
/// <b>Permission</b> claim'lerini ekler. CompanyId → <c>ICurrentUserAccessor.CompanyId</c> →
/// çok-kiracılık query filter/TenantInterceptor; Permission claim'leri → RBAC authorization
/// (handler DB'siz, doğrudan claim okur). İzinler ASP.NET Identity rol claim'lerinde tutulduğundan
/// (ClaimType "Permission"), bu factory <c>RoleManager.GetClaimsAsync</c> ile onları çeker.
///
/// Not: İzinler login anında basılır → rol/izin değişiklikleri yeniden girişte etkinleşir
/// (claim-tabanlı auth'un standart davranışı). Org-switch de yeni şirketin izinleriyle principal'ı
/// yeniden üretmelidir (Faz 3).
/// </summary>
public sealed class ApplicationUserClaimsPrincipalFactory(
    UserManager<ApplicationUser> userManager,
    RoleManager<ApplicationRole> roleManager,
    IOptions<IdentityOptions> optionsAccessor,
    IApplicationDbContext db)
    : UserClaimsPrincipalFactory<ApplicationUser, ApplicationRole>(userManager, roleManager, optionsAccessor)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);

        // Aktif üyelik: varsayılan, yoksa ilk.
        // Saat dilimi de burada alınıyor: belge ve raporlarda tarihler şirketin saatiyle
        // gösteriliyor ve o dönüşüm biçimlendirme sırasında, veritabanına gidemeyecek
        // bir yerde yapılıyor. Şirketten join ile geliyor, ikinci bir sorgu açılmıyor.
        var membership =
            await db.CompanyUsers
                .Where(cu => cu.UserId == user.Id && cu.IsDefault)
                .Join(db.Companies, cu => cu.CompanyId, c => c.Id,
                    (cu, c) => new { cu.CompanyId, cu.Role, c.Timezone })
                .FirstOrDefaultAsync()
            ?? await db.CompanyUsers
                .Where(cu => cu.UserId == user.Id)
                .Join(db.Companies, cu => cu.CompanyId, c => c.Id,
                    (cu, c) => new { cu.CompanyId, cu.Role, c.Timezone })
                .FirstOrDefaultAsync();

        if (membership is null)
            return identity;

        identity.AddClaim(new Claim(ApplicationClaimTypes.CompanyId, membership.CompanyId.ToString()));

        if (!string.IsNullOrWhiteSpace(membership.Timezone))
            identity.AddClaim(new Claim(ApplicationClaimTypes.CompanyTimeZone, membership.Timezone));

        // Rolün izinlerini (Permission rol claim'leri) principal'a bas.
        var role = await roleManager.FindByNameAsync(membership.Role);
        if (role is not null)
        {
            var roleClaims = await roleManager.GetClaimsAsync(role);
            foreach (var permission in roleClaims.Where(c => c.Type == Permissions.ClaimType))
                identity.AddClaim(new Claim(Permissions.ClaimType, permission.Value));
        }

        return identity;
    }
}
