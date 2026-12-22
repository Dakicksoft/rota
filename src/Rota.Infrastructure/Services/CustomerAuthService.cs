using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Infrastructure.Persistence;

namespace Rota.Infrastructure.Services;

/// <summary>
/// Storefront müşteri kimlik doğrulaması.
///
/// <para><b>Kiracı yalıtımı:</b> bu servis müşteri henüz kimliklenmemişken çalıştığı için
/// sorgular <c>IgnoreQueryFilters()</c> ile yapılır ve <c>CompanyId</c> <b>elle</b> süzülür —
/// şirket kimliği daima mağaza anahtarından gelir, istemciden değil. Aynı nedenle yazarken de
/// <c>CompanyId</c> elle atanır (kiracı interceptor'ı HTTP bağlamına dayanır ve burada müşteri
/// bir panel kullanıcısı değildir).</para>
///
/// <para><b>Numaralandırma direnci:</b> "e-posta kayıtlı değil" ile "parola yanlış" ayrı ayrı
/// bildirilmez; her ikisi de aynı mesajı döner ve hesap yokken de parola özeti hesaplanır
/// (<see cref="DummyHash"/>) — yanıt süresi hesabın var olup olmadığını ele vermesin.</para>
/// </summary>
public sealed class CustomerAuthService(
    ApplicationDbContext db,
    ILogger<CustomerAuthService> logger)
    : ICustomerAuthService
{
    private const int TokenBytes = 32;      // 256-bit oturum jetonu
    private const int MinPasswordLength = 8;
    private const string InvalidCredentials = "E-posta veya parola hatalı.";

    private static readonly PasswordHasher<CustomerAccount> Hasher = new();

    /// <summary>
    /// Var olmayan hesapta da doğrulama maliyeti ödensin diye kullanılan sabit özet.
    /// Üretim anındaki parola önemsiz; yalnızca doğrulamanın süresi taklit edilir.
    /// </summary>
    private static readonly string DummyHash =
        Hasher.HashPassword(null!, "cbb2f6de-0a19-4bd4-9d61-3f2c8f5e0c2a");

    private static DateTime UtcNow => DateTime.UtcNow;

    // ── Kayıt / giriş ───────────────────────────────────────────────────────────

    public async Task<CustomerAuthResult> RegisterAsync(
        Guid companyId, Guid storeId, string email, string password, string name,
        string? phone = null, string? userAgent = null, string? ipAddress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return CustomerAuthResult.Fail("Ad soyad gerekli.");
        if (ValidatePassword(password) is { } passwordError)
            return CustomerAuthResult.Fail(passwordError);
        if (!LooksLikeEmail(email))
            return CustomerAuthResult.Fail("Geçerli bir e-posta adresi girin.");

        var normalized = CustomerAccount.Normalize(email);

        var exists = await db.CustomerAccounts.IgnoreQueryFilters()
            .AnyAsync(a => a.CompanyId == companyId && a.Email == normalized && a.Deleted == null, ct);

        if (exists)
        {
            // Kayıtlı adresi ele geçirmeye çalışan birine hesabın varlığını doğrulamıyoruz;
            // meşru kullanıcıya da ne yapacağını söylüyoruz.
            return CustomerAuthResult.Fail(
                "Bu e-posta ile devam edilemiyor. Hesabınız varsa giriş yapın veya parolanızı sıfırlayın.");
        }

        // Vitrinden kaydolan müşteri Fleet-Ops tarafında da bir kişi kaydı olur — sipariş,
        // teslimat ve faturalama zinciri Contact üzerinden yürüyor.
        var contact = Contact.Create(name.Trim(), type: "customer", email: normalized, phone: phone);
        contact.CompanyId = companyId;
        db.Contacts.Add(contact);

        var account = CustomerAccount.Create(contact.Id, normalized, Hasher.HashPassword(null!, password));
        account.CompanyId = companyId;

        var (verifyToken, verifyHash) = NewToken();
        account.IssueEmailVerification(verifyHash, UtcNow);
        db.CustomerAccounts.Add(account);

        var (token, session) = NewSession(account, companyId, storeId, userAgent, ipAddress);
        db.CustomerSessions.Add(session);

        account.RegisterSuccessfulLogin(UtcNow);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Müşteri hesabı açıldı {AccountId} (mağaza {StoreId})", account.Id, storeId);

        return new CustomerAuthResult(
            true, null, account.Id, contact.Id, token, session.ExpiresAt,
            contact.Name, normalized, EmailVerified: false,
            // Doğrulama jetonu çağırana verilir; e-postayı göndermek uç noktanın işi.
            VerificationToken: verifyToken);
    }

    public Task<CustomerAuthResult> LoginAsync(
        Guid companyId, Guid storeId, string email, string password,
        string? userAgent = null, string? ipAddress = null, CancellationToken ct = default) =>
        LoginCoreAsync(companyId, storeId, email, password, userAgent, ipAddress, ct);

    public Task<CustomerAuthResult> LoginToPortalAsync(
        Guid companyId, string email, string password,
        string? userAgent = null, string? ipAddress = null, CancellationToken ct = default) =>
        LoginCoreAsync(companyId, null, email, password, userAgent, ipAddress, ct);

    /// <summary>
    /// Ortak giriş akışı. <paramref name="storeId"/> null ise oturum şirkete bağlanıyor
    /// (kurumsal portal), doluysa mağazaya (vitrin). Kilitlenme, askıya alma ve özet
    /// yükseltme kuralları iki yolda da aynı — ayrı kopya tutmak, birinde düzeltilen
    /// güvenlik davranışının ötekinde eksik kalması demekti.
    /// </summary>
    private async Task<CustomerAuthResult> LoginCoreAsync(
        Guid companyId, Guid? storeId, string email, string password,
        string? userAgent, string? ipAddress, CancellationToken ct)
    {
        var normalized = CustomerAccount.Normalize(email ?? "");

        var account = await db.CustomerAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.Email == normalized && a.Deleted == null, ct);

        if (account is null)
        {
            // Sabit maliyet: hesap yokken de bir özet doğrulaması yapılır.
            Hasher.VerifyHashedPassword(null!, DummyHash, password ?? "");
            return CustomerAuthResult.Fail(InvalidCredentials);
        }

        var now = UtcNow;
        if (!account.IsActive)
            return CustomerAuthResult.Fail("Hesabınız askıya alınmış. Mağaza ile iletişime geçin.");

        if (account.IsLockedOut(now))
        {
            var minutes = Math.Max(1, (int)Math.Ceiling((account.LockoutEndsAt!.Value - now).TotalMinutes));
            return CustomerAuthResult.Fail($"Çok fazla hatalı deneme. {minutes} dakika sonra tekrar deneyin.");
        }

        var verify = Hasher.VerifyHashedPassword(null!, account.PasswordHash, password ?? "");
        if (verify == PasswordVerificationResult.Failed)
        {
            account.RegisterFailedLogin(now);
            await db.SaveChangesAsync(ct);
            return CustomerAuthResult.Fail(InvalidCredentials);
        }

        // Identity özet biçimi eskidiyse (iterasyon sayısı arttıysa) sessizce yükselt.
        if (verify == PasswordVerificationResult.SuccessRehashNeeded)
            account.SetPassword(Hasher.HashPassword(null!, password!));

        account.RegisterSuccessfulLogin(now);

        var (token, session) = NewSession(account, companyId, storeId, userAgent, ipAddress);
        db.CustomerSessions.Add(session);
        await db.SaveChangesAsync(ct);

        var contact = await db.Contacts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == account.ContactId, ct);

        return new CustomerAuthResult(
            true, null, account.Id, account.ContactId, token, session.ExpiresAt,
            contact?.Name, account.Email, account.EmailVerifiedAt is not null);
    }

    public Task<CustomerSessionInfo?> ValidatePortalTokenAsync(
        string token, Guid companyId, CancellationToken ct = default) =>
        // StoreId == null koşulu şart: vitrinde alınmış bir jeton portalda geçmemeli.
        ValidateCoreAsync(token, s => s.CompanyId == companyId && s.StoreId == null, ct);

    public Task<CustomerSessionInfo?> ValidateTokenAsync(
        string token, Guid storeId, CancellationToken ct = default) =>
        ValidateCoreAsync(token, s => s.StoreId == storeId, ct);

    /// <summary>
    /// Ortak jeton doğrulaması. <paramref name="scope"/> oturumun hangi kapsamda geçerli
    /// sayılacağını belirliyor: vitrinde mağaza, portalda şirket. Kalan kurallar (süre,
    /// iptal, askıya alınmış hesap, silinmiş kişi) iki yolda da aynı ve tek yerde duruyor.
    /// </summary>
    private async Task<CustomerSessionInfo?> ValidateCoreAsync(
        string token,
        System.Linq.Expressions.Expression<Func<CustomerSession, bool>> scope,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;

        var hash = HashToken(token);
        var now = UtcNow;

        var row = await db.CustomerSessions.IgnoreQueryFilters()
            .Where(s => s.TokenHash == hash)
            .Where(scope)
            .Join(db.CustomerAccounts.IgnoreQueryFilters(),
                s => s.CustomerAccountId, a => a.Id,
                (s, a) => new { Session = s, Account = a })
            .FirstOrDefaultAsync(ct);

        if (row is null) return null;
        if (!row.Session.IsUsable(now)) return null;
        if (!row.Account.IsActive || row.Account.Deleted != null) return null;

        // Kiracı kapsamı hesabın şirketinden geliyor: kimlik eşitliğiyle arama tek başına
        // güvenli görünse de, kapsam yerelde yazılı olmadıkça doğruluğu uzaktaki bir
        // varsayıma bağlı kalır.
        var contact = await db.Contacts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                c => c.Id == row.Account.ContactId
                     && c.CompanyId == row.Account.CompanyId
                     && c.Deleted == null, ct);

        if (contact is null) return null;

        return new CustomerSessionInfo(
            row.Account.Id, row.Account.ContactId, row.Account.CompanyId, row.Session.StoreId,
            contact.Name, row.Account.Email, row.Account.EmailVerifiedAt is not null);
    }

    public async Task LogoutAsync(string token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token)) return;

        var hash = HashToken(token);
        var session = await db.CustomerSessions.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TokenHash == hash, ct);

        if (session is null) return;

        session.Revoke(UtcNow);
        await db.SaveChangesAsync(ct);
    }

    // ── Parola yönetimi ─────────────────────────────────────────────────────────

    public async Task<CustomerAuthResult> ChangePasswordAsync(
        Guid customerAccountId, string currentPassword, string newPassword, CancellationToken ct = default)
    {
        if (ValidatePassword(newPassword) is { } error)
            return CustomerAuthResult.Fail(error);

        var account = await db.CustomerAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.Id == customerAccountId && a.Deleted == null, ct);

        if (account is null) return CustomerAuthResult.Fail("Hesap bulunamadı.");

        if (Hasher.VerifyHashedPassword(null!, account.PasswordHash, currentPassword ?? "")
            == PasswordVerificationResult.Failed)
            return CustomerAuthResult.Fail("Mevcut parolanız hatalı.");

        account.SetPassword(Hasher.HashPassword(null!, newPassword));

        // Parola değişti: diğer cihazlardaki oturumlar düşsün.
        await RevokeSessionsAsync(account.Id, ct);
        await db.SaveChangesAsync(ct);

        return new CustomerAuthResult(true, Email: account.Email);
    }

    public async Task<string?> RequestPasswordResetAsync(
        Guid companyId, string email, CancellationToken ct = default)
    {
        var normalized = CustomerAccount.Normalize(email ?? "");
        var account = await db.CustomerAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.Email == normalized && a.Deleted == null, ct);

        // Hesap yoksa da çağıran başarı görür — varlık sızdırmamak için jeton sessizce üretilmez.
        if (account is null || !account.IsActive) return null;

        var (token, hash) = NewToken();
        account.IssuePasswordReset(hash, UtcNow);
        await db.SaveChangesAsync(ct);

        return token;
    }

    public async Task<CustomerAuthResult> ResetPasswordAsync(
        Guid companyId, string email, string token, string newPassword, CancellationToken ct = default)
    {
        if (ValidatePassword(newPassword) is { } error)
            return CustomerAuthResult.Fail(error);

        var normalized = CustomerAccount.Normalize(email ?? "");
        var account = await db.CustomerAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.Email == normalized && a.Deleted == null, ct);

        if (account is null)
            return CustomerAuthResult.Fail("Sıfırlama bağlantısı geçersiz veya süresi dolmuş.");

        if (!account.ResetPassword(HashToken(token ?? ""), Hasher.HashPassword(null!, newPassword), UtcNow))
            return CustomerAuthResult.Fail("Sıfırlama bağlantısı geçersiz veya süresi dolmuş.");

        await RevokeSessionsAsync(account.Id, ct);
        await db.SaveChangesAsync(ct);

        return new CustomerAuthResult(true, Email: account.Email);
    }

    // ── E-posta doğrulama ───────────────────────────────────────────────────────

    public async Task<CustomerAuthResult> ConfirmEmailAsync(
        Guid companyId, string email, string token, CancellationToken ct = default)
    {
        var normalized = CustomerAccount.Normalize(email ?? "");
        var account = await db.CustomerAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.Email == normalized && a.Deleted == null, ct);

        if (account is null)
            return CustomerAuthResult.Fail("Doğrulama bağlantısı geçersiz veya süresi dolmuş.");

        if (account.EmailVerifiedAt is not null)
            return new CustomerAuthResult(true, Email: account.Email, EmailVerified: true);

        if (!account.ConfirmEmail(HashToken(token ?? ""), UtcNow))
            return CustomerAuthResult.Fail("Doğrulama bağlantısı geçersiz veya süresi dolmuş.");

        await db.SaveChangesAsync(ct);
        return new CustomerAuthResult(true, Email: account.Email, EmailVerified: true);
    }

    public async Task<string?> ResendEmailVerificationAsync(
        Guid companyId, string email, CancellationToken ct = default)
    {
        var normalized = CustomerAccount.Normalize(email ?? "");
        var account = await db.CustomerAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.Email == normalized && a.Deleted == null, ct);

        if (account is null || account.EmailVerifiedAt is not null) return null;

        var (token, hash) = NewToken();
        account.IssueEmailVerification(hash, UtcNow);
        await db.SaveChangesAsync(ct);

        return token;
    }

    // ── Operatör tarafı ─────────────────────────────────────────────────────────

    public async Task<CustomerAuthResult> CreateAccountForContactAsync(
        Guid contactId, string? email = null, string? password = null, CancellationToken ct = default)
    {
        // Bu yol panelden çağrılır: kiracı süzgeci zaten devrede, kişi de o kiracıya ait.
        var contact = await db.Contacts.FirstOrDefaultAsync(c => c.Id == contactId, ct);
        if (contact is null) return CustomerAuthResult.Fail("Kişi bulunamadı.");

        var address = email ?? contact.Email;
        if (string.IsNullOrWhiteSpace(address) || !LooksLikeEmail(address))
            return CustomerAuthResult.Fail("Hesap açmak için geçerli bir e-posta gerekli.");

        var normalized = CustomerAccount.Normalize(address);

        if (await db.CustomerAccounts.AnyAsync(a => a.ContactId == contactId, ct))
            return CustomerAuthResult.Fail("Bu kişinin zaten bir giriş hesabı var.");

        if (await db.CustomerAccounts.AnyAsync(a => a.Email == normalized, ct))
            return CustomerAuthResult.Fail("Bu e-posta başka bir hesapta kullanılıyor.");

        var initial = password ?? GeneratePassword();
        if (ValidatePassword(initial) is { } error) return CustomerAuthResult.Fail(error);

        var account = CustomerAccount.Create(contactId, normalized, Hasher.HashPassword(null!, initial));
        account.CompanyId = contact.CompanyId;
        db.CustomerAccounts.Add(account);

        // Kişi tipi müşteriye çekilir — sipariş/vitrin akışları bu tipe bakıyor.
        if (contact.Type != "customer") contact.SetType("customer");

        await db.SaveChangesAsync(ct);

        // Parola yalnızca burada, bir kez döner; saklanmaz.
        return new CustomerAuthResult(
            true, null, account.Id, contactId, Token: initial, Email: normalized, Name: contact.Name);
    }

    public async Task<CustomerAuthResult> SetPasswordAsync(
        Guid customerAccountId, string? password = null, CancellationToken ct = default)
    {
        var account = await db.CustomerAccounts.FirstOrDefaultAsync(a => a.Id == customerAccountId, ct);
        if (account is null) return CustomerAuthResult.Fail("Hesap bulunamadı.");

        var value = password ?? GeneratePassword();
        if (ValidatePassword(value) is { } error) return CustomerAuthResult.Fail(error);

        account.SetPassword(Hasher.HashPassword(null!, value));
        await RevokeSessionsAsync(account.Id, ct);
        await db.SaveChangesAsync(ct);

        return new CustomerAuthResult(true, null, account.Id, account.ContactId, Token: value, Email: account.Email);
    }

    public async Task<bool> SetActiveAsync(Guid customerAccountId, bool isActive, CancellationToken ct = default)
    {
        var account = await db.CustomerAccounts.FirstOrDefaultAsync(a => a.Id == customerAccountId, ct);
        if (account is null) return false;

        if (isActive) account.Activate();
        else
        {
            account.Deactivate();
            await RevokeSessionsAsync(account.Id, ct);   // askıya alınan hesabın oturumu da düşer
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ClearLockoutAsync(Guid customerAccountId, CancellationToken ct = default)
    {
        var account = await db.CustomerAccounts.FirstOrDefaultAsync(a => a.Id == customerAccountId, ct);
        if (account is null) return false;

        account.ClearLockout();
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<int> RevokeAllSessionsAsync(Guid customerAccountId, CancellationToken ct = default)
    {
        var count = await RevokeSessionsAsync(customerAccountId, ct);
        await db.SaveChangesAsync(ct);
        return count;
    }

    public async Task<CustomerAccountStatus?> GetStatusByContactAsync(Guid contactId, CancellationToken ct = default)
    {
        var account = await db.CustomerAccounts.FirstOrDefaultAsync(a => a.ContactId == contactId, ct);
        if (account is null) return null;

        var now = UtcNow;
        var sessions = await db.CustomerSessions
            .CountAsync(s => s.CustomerAccountId == account.Id && s.RevokedAt == null && s.ExpiresAt > now, ct);

        return new CustomerAccountStatus(
            account.Id, account.ContactId, account.Email, account.IsActive,
            account.EmailVerifiedAt is not null, account.LastLoginAt,
            account.IsLockedOut(now) ? account.LockoutEndsAt : null, sessions);
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    /// <summary>Açık oturumları iptal eder; <c>SaveChanges</c> çağırana bırakılır.</summary>
    private async Task<int> RevokeSessionsAsync(Guid customerAccountId, CancellationToken ct)
    {
        var now = UtcNow;
        var open = await db.CustomerSessions.IgnoreQueryFilters()
            .Where(s => s.CustomerAccountId == customerAccountId && s.RevokedAt == null && s.ExpiresAt > now)
            .ToListAsync(ct);

        foreach (var session in open) session.Revoke(now);
        return open.Count;
    }

    private static (string Token, CustomerSession Session) NewSession(
        CustomerAccount account, Guid companyId, Guid? storeId, string? userAgent, string? ipAddress)
    {
        var (token, hash) = NewToken();

        var session = storeId is { } store
            ? CustomerSession.Create(account.Id, store, hash, UtcNow, userAgent, ipAddress)
            : CustomerSession.CreateForPortal(account.Id, hash, UtcNow, userAgent, ipAddress);
        session.CompanyId = companyId;
        return (token, session);
    }

    /// <summary>Rastgele jeton üretir; yalnızca özeti saklanacağı için ham değer bir kez döner.</summary>
    private static (string Token, string Hash) NewToken()
    {
        var token = Base64Url(RandomNumberGenerator.GetBytes(TokenBytes));
        return (token, HashToken(token));
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Operatör hesap açtığında verilen geçici parola — okunabilir ama tahmin edilemez.</summary>
    private static string GeneratePassword()
    {
        // Karışan karakterler (0/O, 1/l/I) dışarıda: parola telefonda okunacak.
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!*-_?";
        const string all = upper + lower + digits + symbols;

        // Her sınıftan en az bir karakter — ValidatePassword kuralını garanti eder.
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

    /// <summary>Parola kuralı — sağlanmıyorsa hata mesajı, sağlanıyorsa <c>null</c>.</summary>
    private static string? ValidatePassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
            return $"Parola en az {MinPasswordLength} karakter olmalı.";
        if (!password.Any(char.IsUpper)) return "Parola en az bir büyük harf içermeli.";
        if (!password.Any(char.IsLower)) return "Parola en az bir küçük harf içermeli.";
        if (!password.Any(char.IsDigit)) return "Parola en az bir rakam içermeli.";
        return null;
    }

    /// <summary>Kaba biçim denetimi — asıl doğrulama e-posta bağlantısıyla yapılır.</summary>
    private static bool LooksLikeEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var at = value.IndexOf('@');
        return at > 0 && at < value.Length - 1 && value.IndexOf('.', at) > at + 1 && !value.Contains(' ');
    }
}
