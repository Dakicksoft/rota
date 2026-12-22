using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Identities;

namespace Rota.Api.Identity;

/// <summary>
/// Konsola girmemesi gereken hesapları giriş anında eler: <b>askıya alınmış</b> hesaplar ve
/// <b>hiçbir şirkete üye olmayan</b> hesaplar.
///
/// <para><b>Neden burada:</b> kontrolü her uç noktaya tek tek koymak yerine
/// <see cref="SignInManager{TUser}.CanSignInAsync"/> geçersiz kılınıyor. Parola girişi, iki
/// adımlı doğrulama ve Google/Microsoft girişlerinin tamamı <c>PreSignInCheck</c> üzerinden
/// buraya uğruyor, dolayısıyla sonradan eklenen bir giriş yolu da kendiliğinden kapsam
/// içinde kalıyor.</para>
///
/// <para><b>Askıya alınmış hesap:</b> <c>IsActive</c> alanı vardı ve konsolun "hesabı askıya
/// al" düğmesi onu yazıyordu, ama giriş yolunda kimse okumuyordu — askıya alınan kullanıcı
/// ertesi gün de girip sipariş kapatabiliyordu. Var olan oturumlar bu kontrole takılmıyor;
/// onları <see cref="ApplicationUser.Deactivate"/> güvenlik damgasını değiştirerek
/// düşürüyor.</para>
///
/// <para><b>Şirketsiz hesap:</b> üyeliği kaldırılan kullanıcının hesabı duruyor ve girişi
/// çalışıyordu, ama principal'ına <c>CompanyId</c> talebi basılmadığı için konsolun tamamı
/// açılıp her ekranda ayrı ayrı hata veriyordu. Bunun bir "yanlış ekran" sorunu olmadığına
/// karar verildi: konsola girmemesi gereken biri giriyordu, o yüzden kapı girişte.</para>
///
/// <para>Reddin gerekçesi kullanıcıya söylenmiyor, yalnızca günlüğe yazılıyor: giriş ekranı
/// "hesabınız askıda" ya da "şirketiniz yok" deseydi, eline parola geçen biri o parolanın
/// doğru olduğunu öğrenirdi.</para>
/// </summary>
public sealed class ApplicationSignInManager(
    UserManager<ApplicationUser> userManager,
    IHttpContextAccessor contextAccessor,
    IUserClaimsPrincipalFactory<ApplicationUser> claimsFactory,
    IOptions<IdentityOptions> optionsAccessor,
    ILogger<SignInManager<ApplicationUser>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<ApplicationUser> confirmation,
    IApplicationDbContext db)
    : SignInManager<ApplicationUser>(
        userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
{
    public override async Task<bool> CanSignInAsync(ApplicationUser user)
    {
        if (!user.IsActive)
        {
            Logger.LogWarning("Askıya alınmış hesapla giriş denemesi: {UserId}", user.Id);
            return false;
        }

        // Üyelik tablosu kiracı süzgecine tabi değil (CompanyUser, ICompanyScoped değil):
        // sorgu, isteğin bağlamındaki şirketten bağımsız olarak doğru cevabı veriyor.
        // Zaten burada henüz bir bağlam yok — talepler bu kontrolden sonra basılıyor.
        if (!await db.CompanyUsers.AnyAsync(m => m.UserId == user.Id))
        {
            Logger.LogWarning("Şirket üyeliği olmayan hesapla giriş denemesi: {UserId}", user.Id);
            return false;
        }

        // E-posta doğrulaması gibi standart kurallar temel sınıfta duruyor.
        return await base.CanSignInAsync(user);
    }
}
