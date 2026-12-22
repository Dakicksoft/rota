using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Identities;
using Rota.Infrastructure.Persistence;

namespace Rota.Infrastructure.Services;

/// <summary>
/// Sürücülerin mobil uygulama giriş hesapları.
///
/// <para><b>Neden ayrı bir servis:</b> hesap açmak tek bir tabloya yazmak değil — kullanıcı
/// kaydı (ASP.NET Identity), şirket üyeliği ve sürücü bağı birlikte kurulmalı. Üçü ayrı ayrı
/// yazılsaydı ortada kalan bir adım, giriş yapabilen ama hiçbir şirkete bağlı olmayan bir
/// hesap bırakırdı: o hesapla açılan oturumda kiracı süzgeci devre dışı kalıyor ve mobilden
/// yazılan her kayıt (koli okutma, teslim kanıtı) sahipsiz bir şirketle kaydediliyor.</para>
///
/// <para><b>Parolayı yönetici seçmiyor.</b> Sistem geçici bir parola üretiyor, ekranda bir kez
/// gösteriliyor ve sürücü ilk girişte kendi parolasını kuruyor. Yöneticinin seçtiği bir parola,
/// ilk girişten sonra da bilinen bir parola olarak kalırdı.</para>
/// </summary>
public sealed class DriverAccountService(
    ApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    ICurrentUserAccessor currentUser,
    ILogger<DriverAccountService> logger)
    : IDriverAccountService
{
    public async Task<DriverAccountResult> CreateAccountAsync(Guid driverId, CancellationToken ct = default)
    {
        if (currentUser.CompanyId is not { } companyId)
            return DriverAccountResult.Fail("Aktif şirket bulunamadı.");

        // Kiracı süzgeci devrede: başka şirketin sürücüsü buradan bulunamaz.
        var driver = await db.Drivers.FirstOrDefaultAsync(d => d.Id == driverId, ct);
        if (driver is null) return DriverAccountResult.Fail("Sürücü bulunamadı.");

        if (driver.UserId is not null)
            return DriverAccountResult.Fail(
                "Bu sürücünün zaten bir giriş hesabı var. Parolasını sıfırlayabilirsiniz.");

        var email = driver.Email?.Trim().ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(email) || !LooksLikeEmail(email))
            return DriverAccountResult.Fail(
                "Giriş hesabı için sürücünün geçerli bir e-posta adresi gerekli. Önce künyesine ekleyin.");

        // Var olan bir kullanıcıya bağlanmıyoruz: o hesap başka birine (belki bir konsol
        // yöneticisine) ait olabilir ve ona geçici parola vermek, hesabı devralmak olurdu.
        // Karşılaştırma normalleştirilmiş sütun üzerinden: Identity'nin kendi arama yolu bu
        // ve büyük/küçük harf farkıyla ikinci bir hesap açılmasını engelliyor.
        var normalizedEmail = email.ToUpperInvariant();

        if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail, ct))
            return DriverAccountResult.Fail(
                "Bu e-posta ile bir kullanıcı zaten var. Sürücünün künyesine başka bir adres yazın.");

        var password = GeneratePassword();
        var (firstName, lastName) = SplitName(driver.Name);

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = firstName,
            LastName = lastName,
            Provider = "Local",
            PhoneNumber = Truncate(driver.Phone, 15),
            TimeZoneId = "Europe/Istanbul",
            // Sürücü kendi e-postasına gelen bir bağlantıya tıklayamayabilir: hesabı açan
            // yönetici zaten adresi künyeye kendi yazdı. Doğrulama beklenirse giriş hiç
            // açılmaz — SignIn.RequireConfirmedEmail açık.
            EmailConfirmed = true,
        };

        user.RequirePasswordChange();

        // Üç yazma tek sınırda: arada düşen bir adım, sahipsiz bir kullanıcı ya da hesabı
        // olduğunu sanan ama giremeyen bir sürücü bırakırdı.
        await using var transaction = await db.BeginTransactionAsync(ct);

        var created = await userManager.CreateAsync(user, password);

        if (!created.Succeeded)
            return DriverAccountResult.Fail(
                string.Join(" ", created.Errors.Select(e => e.Description)));

        // Üyelik olmadan CompanyId claim'i basılmıyor; o claim olmadan kiracı süzgeci
        // kapanıyor ve mobilden yazılan kayıtlar şirketsiz kalıyor.
        db.CompanyUsers.Add(CompanyUser.Create(user.Id, companyId, SystemRoles.Driver, isDefault: true));
        driver.LinkUser(user.Id);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        logger.LogInformation(
            "Sürücü giriş hesabı açıldı: sürücü {DriverId}, kullanıcı {UserId}", driver.Id, user.Id);

        return new DriverAccountResult(true, null, email, password);
    }

    public async Task<DriverAccountResult> ResetPasswordAsync(Guid driverId, CancellationToken ct = default)
    {
        var driver = await db.Drivers.FirstOrDefaultAsync(d => d.Id == driverId, ct);
        if (driver is null) return DriverAccountResult.Fail("Sürücü bulunamadı.");

        if (driver.UserId is not { } userId)
            return DriverAccountResult.Fail("Bu sürücünün giriş hesabı yok. Önce hesap açın.");

        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return DriverAccountResult.Fail("Giriş hesabı bulunamadı.");

        var password = GeneratePassword();

        // Sıfırlama jetonu üzerinden gidiliyor: eski parolayı bilmeden değiştirmenin
        // Identity'deki desteklenen yolu bu.
        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var result = await userManager.ResetPasswordAsync(user, token, password);

        if (!result.Succeeded)
            return DriverAccountResult.Fail(string.Join(" ", result.Errors.Select(e => e.Description)));

        // Bayrak yeniden kalkıyor: elindeki jeton bir süre daha geçerli olsa bile o
        // oturumla artık hiçbir görev ucuna girilemiyor — sürücü parola ekranına düşüyor.
        user.RequirePasswordChange();

        // Damga değişince yenileme jetonu da geçersizleşiyor; erişim jetonunun ömrü
        // dolduğunda eski telefondaki oturum kendiliğinden kapanıyor.
        await userManager.UpdateSecurityStampAsync(user);
        await userManager.UpdateAsync(user);

        logger.LogInformation("Sürücü parolası sıfırlandı: sürücü {DriverId}", driver.Id);

        return new DriverAccountResult(true, null, user.Email, password);
    }

    public async Task<DriverAccountResult> ChangeOwnPasswordAsync(
        Guid userId, string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return DriverAccountResult.Fail("Hesap bulunamadı.");

        if (string.IsNullOrWhiteSpace(newPassword))
            return DriverAccountResult.Fail("Yeni parolanızı girin.");

        // Geçici parolayı yeniden kurmaya izin vermiyoruz: bayrak kalkar ama parola
        // yöneticinin bildiği parola olarak kalırdı.
        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
            return DriverAccountResult.Fail("Yeni parola eskisinden farklı olmalı.");

        var result = await userManager.ChangePasswordAsync(user, currentPassword, newPassword);

        if (!result.Succeeded)
        {
            // Identity yanlış parolayı da parola kuralı ihlalini de aynı listede döndürüyor;
            // ayırt edilebilen tek durum "PasswordMismatch".
            var mismatch = result.Errors.Any(e => e.Code == "PasswordMismatch");

            return DriverAccountResult.Fail(mismatch
                ? "Mevcut parolanız hatalı."
                : string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        user.PasswordChanged();
        await userManager.UpdateAsync(user);

        logger.LogInformation("Sürücü kendi parolasını belirledi: kullanıcı {UserId}", userId);

        return new DriverAccountResult(true, null, user.Email);
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Telefonda okunup elle yazılacak bir parola üretir.
    ///
    /// <para>Karıştırılan karakterler (0/O, 1/l/I) dışarıda: parola yazılı bir kâğıttan ya da
    /// ekrandan okunuyor ve yanlış okunan bir karakter, hesabın kilitlenmesine kadar giden
    /// beş hatalı denemenin ilki oluyor.</para>
    /// </summary>
    private static string GeneratePassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!*-_?";
        const string all = upper + lower + digits + symbols;

        // Her sınıftan en az bir karakter — Identity parola kuralını (büyük, küçük, rakam,
        // alfanümerik olmayan, en az 8) garanti eder.
        Span<char> buffer =
        [
            upper[RandomNumberGenerator.GetInt32(upper.Length)],
            lower[RandomNumberGenerator.GetInt32(lower.Length)],
            digits[RandomNumberGenerator.GetInt32(digits.Length)],
            symbols[RandomNumberGenerator.GetInt32(symbols.Length)],
            .. Enumerable.Range(0, 8).Select(_ => all[RandomNumberGenerator.GetInt32(all.Length)]),
        ];

        // Sabit sınıf sırasını gizlemek için karıştır (Fisher-Yates).
        for (var i = buffer.Length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (buffer[i], buffer[j]) = (buffer[j], buffer[i]);
        }

        return new string(buffer);
    }

    /// <summary>
    /// Sürücünün adını Identity'nin beklediği iki alana böler. Son kelime soyad sayılıyor;
    /// tek kelimelik adlarda soyad alanı ada eşitleniyor — iki alan da <c>NOT NULL</c>.
    /// </summary>
    private static (string First, string Last) SplitName(string name)
    {
        var parts = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return parts.Length switch
        {
            0 => ("Sürücü", "Sürücü"),
            1 => (parts[0], parts[0]),
            _ => (string.Join(' ', parts[..^1]), parts[^1]),
        };
    }

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null
        : value.Length <= max ? value
        : value[..max];

    /// <summary>Kaba biçim denetimi — adres yöneticinin künyeye yazdığı adres.</summary>
    private static bool LooksLikeEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var at = value.IndexOf('@');
        return at > 0 && at < value.Length - 1 && value.IndexOf('.', at) > at + 1 && !value.Contains(' ');
    }
}
