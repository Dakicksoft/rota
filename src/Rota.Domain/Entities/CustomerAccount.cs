using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Storefront müşterisinin giriş hesabı. İş verisi <see cref="Contact"/>'ta kalır; burada yalnızca
/// kimlik doğrulama durumu tutulur — böylece kişi DTO'ları parola özetini yanlışlıkla dışarı
/// sızdıramaz ve portal hesabı olmayan (B2B) kişilerde bu satır hiç oluşmaz.
///
/// <para><b>Kapsam:</b> hesap şirkete aittir (mağazaya değil) — aynı şirketin birden çok mağazası
/// varsa müşteri tek hesapla hepsinden alışveriş yapar. <see cref="Email"/> şirket içinde tekildir;
/// farklı kiracılarda aynı e-posta serbesttir.</para>
///
/// <para><b>Parola:</b> yalnızca özet saklanır; özetleme Infrastructure katmanının işidir
/// (ASP.NET Identity <c>PasswordHasher</c>) — Domain ham parolayı hiç görmez.</para>
/// </summary>
public sealed class CustomerAccount : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    /// <summary>Art arda kaç başarısız denemeden sonra hesap geçici kilitlenir.</summary>
    public const int MaxFailedAttempts = 5;

    /// <summary>Kilit süresi — kaba kuvvet denemesini yavaşlatır, meşru kullanıcıyı kalıcı dışlamaz.</summary>
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    /// <summary>E-posta doğrulama ve parola sıfırlama bağlantılarının ömrü.</summary>
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(24);

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Hesabın bağlı olduğu kişi kaydı (Fleet-Ops <see cref="Contact"/>).</summary>
    public Guid ContactId { get; private set; }

    /// <summary>Giriş kimliği. Şirket kapsamında tekil, küçük harfe normalize edilmiş.</summary>
    public string Email { get; private set; } = null!;

    public string PasswordHash { get; private set; } = null!;

    public DateTime? EmailVerifiedAt { get; private set; }
    public DateTime? LastLoginAt { get; private set; }

    public int FailedLoginCount { get; private set; }
    public DateTime? LockoutEndsAt { get; private set; }

    /// <summary>Hesap operatör tarafından askıya alındıysa giriş engellenir.</summary>
    public bool IsActive { get; private set; } = true;

    // Doğrulama/sıfırlama jetonları da özet olarak saklanır: veritabanını okuyan biri
    // ham jetonu ele geçirip hesap devralamasın.
    public string? EmailVerificationTokenHash { get; private set; }
    public DateTime? EmailVerificationExpiresAt { get; private set; }
    public string? PasswordResetTokenHash { get; private set; }
    public DateTime? PasswordResetExpiresAt { get; private set; }

    private CustomerAccount() { }

    public static CustomerAccount Create(Guid contactId, string email, string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        if (contactId == Guid.Empty) throw new ArgumentException("Kişi kimliği gerekli.", nameof(contactId));

        return new CustomerAccount
        {
            PublicId = PublicIdGenerator.New("cust"),
            ContactId = contactId,
            Email = Normalize(email),
            PasswordHash = passwordHash,
        };
    }

    /// <summary>Giriş kimliğini karşılaştırmadan önce daima bundan geçir.</summary>
    public static string Normalize(string email) => email.Trim().ToLowerInvariant();

    /// <summary>Kilit süresi dolmuşsa hesap artık kilitli sayılmaz.</summary>
    public bool IsLockedOut(DateTime utcNow) => LockoutEndsAt is { } until && until > utcNow;

    /// <summary>Giriş yapmaya uygun mu — askıya alınmış ve kilitli hesaplar hariç.</summary>
    public bool CanSignIn(DateTime utcNow) => IsActive && !IsLockedOut(utcNow);

    public void RegisterFailedLogin(DateTime utcNow)
    {
        FailedLoginCount++;
        if (FailedLoginCount >= MaxFailedAttempts)
        {
            LockoutEndsAt = utcNow.Add(LockoutDuration);
            FailedLoginCount = 0;   // kilit açıldığında sayaç sıfırdan başlar
        }
    }

    public void RegisterSuccessfulLogin(DateTime utcNow)
    {
        FailedLoginCount = 0;
        LockoutEndsAt = null;
        LastLoginAt = utcNow;
    }

    public void SetPassword(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        PasswordHash = passwordHash;
        // Parola değişince bekleyen sıfırlama bağlantısı ve kilit geçersizleşir.
        PasswordResetTokenHash = null;
        PasswordResetExpiresAt = null;
        FailedLoginCount = 0;
        LockoutEndsAt = null;
    }

    public void SetEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        var normalized = Normalize(email);
        if (normalized == Email) return;

        Email = normalized;
        // Yeni adres yeniden doğrulanmalı — aksi hâlde doğrulanmış bir hesap
        // doğrulanmamış bir adrese taşınabilirdi.
        EmailVerifiedAt = null;
        EmailVerificationTokenHash = null;
        EmailVerificationExpiresAt = null;
    }

    public void IssueEmailVerification(string tokenHash, DateTime utcNow)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        EmailVerificationTokenHash = tokenHash;
        EmailVerificationExpiresAt = utcNow.Add(TokenLifetime);
    }

    /// <summary>Doğrulama jetonunu tüketir. Yanlış/süresi geçmişse <c>false</c> döner ve durum değişmez.</summary>
    public bool ConfirmEmail(string tokenHash, DateTime utcNow)
    {
        if (EmailVerificationTokenHash is null || EmailVerificationExpiresAt is null) return false;
        if (EmailVerificationExpiresAt <= utcNow) return false;
        if (!FixedTimeEquals(EmailVerificationTokenHash, tokenHash)) return false;

        EmailVerifiedAt = utcNow;
        EmailVerificationTokenHash = null;
        EmailVerificationExpiresAt = null;
        return true;
    }

    public void IssuePasswordReset(string tokenHash, DateTime utcNow)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        PasswordResetTokenHash = tokenHash;
        PasswordResetExpiresAt = utcNow.Add(TokenLifetime);
    }

    /// <summary>Sıfırlama jetonu geçerliyse yeni parolayı yazar; jeton tek kullanımlıktır.</summary>
    public bool ResetPassword(string tokenHash, string newPasswordHash, DateTime utcNow)
    {
        if (PasswordResetTokenHash is null || PasswordResetExpiresAt is null) return false;
        if (PasswordResetExpiresAt <= utcNow) return false;
        if (!FixedTimeEquals(PasswordResetTokenHash, tokenHash)) return false;

        SetPassword(newPasswordHash);   // bekleyen jetonu ve kilidi de temizler
        return true;
    }

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;

    /// <summary>Operatörün elle kilidi açması.</summary>
    public void ClearLockout()
    {
        FailedLoginCount = 0;
        LockoutEndsAt = null;
    }

    /// <summary>
    /// Jeton özetlerini karşılaştırırken erken çıkış yapmayan karşılaştırma — eşleşen ön ek
    /// uzunluğunun süreye yansımasını (zamanlama sızıntısı) engeller.
    /// </summary>
    private static bool FixedTimeEquals(string a, string b) =>
        System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));
}

/// <summary>
/// Müşterinin açık oturumu. Jetonun kendisi değil, SHA-256 özeti saklanır — veritabanı sızsa bile
/// oturum devralınamaz. Satır tutmak jetonu iptal edilebilir kılar (çıkış, parola değişimi,
/// operatörün oturumu kapatması); durumsuz bir JWT'de bu mümkün olmazdı.
/// </summary>
public sealed class CustomerSession : BaseEntity, ICompanyScoped
{
    /// <summary>Oturum ömrü — vitrin oturumu için makul; her istekte uzatılmaz.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public Guid CompanyId { get; set; }

    public Guid CustomerAccountId { get; private set; }

    /// <summary>
    /// Oturumun açıldığı mağaza — jeton başka mağazada kullanılamaz.
    ///
    /// <para><b>Kurumsal portalda boş:</b> portal bir mağazaya değil şirkete bağlı ve bir
    /// şirketin hiç mağazası olmayabilir. Boş olduğunda jeton yalnızca portal kapsamında
    /// geçerlidir; vitrin uçlarında kullanılamaz. Ayrım kasıtlı: vitrin jetonuyla portal
    /// verisine (sevkiyat, fatura) ulaşılamamalı, tersi de öyle.</para>
    /// </summary>
    public Guid? StoreId { get; private set; }

    public string TokenHash { get; private set; } = null!;

    public DateTime ExpiresAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }

    public string? UserAgent { get; private set; }
    public string? IpAddress { get; private set; }

    private CustomerSession() { }

    /// <summary>Vitrin oturumu — mağazaya bağlı.</summary>
    public static CustomerSession Create(
        Guid customerAccountId, Guid storeId, string tokenHash, DateTime utcNow,
        string? userAgent = null, string? ipAddress = null) =>
        Build(customerAccountId, storeId, tokenHash, utcNow, userAgent, ipAddress);

    /// <summary>Kurumsal portal oturumu — mağaza yok, kapsam şirket.</summary>
    public static CustomerSession CreateForPortal(
        Guid customerAccountId, string tokenHash, DateTime utcNow,
        string? userAgent = null, string? ipAddress = null) =>
        Build(customerAccountId, null, tokenHash, utcNow, userAgent, ipAddress);

    private static CustomerSession Build(
        Guid customerAccountId, Guid? storeId, string tokenHash, DateTime utcNow,
        string? userAgent, string? ipAddress)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);

        return new CustomerSession
        {
            CustomerAccountId = customerAccountId,
            StoreId = storeId,
            TokenHash = tokenHash,
            ExpiresAt = utcNow.Add(Lifetime),
            // Uzun kuyruklu değerler kesilir: denetim için yeterli, şişirme saldırısına kapalı.
            UserAgent = userAgent?.Length > 400 ? userAgent[..400] : userAgent,
            IpAddress = ipAddress?.Length > 64 ? ipAddress[..64] : ipAddress,
        };
    }

    public bool IsUsable(DateTime utcNow) => RevokedAt is null && ExpiresAt > utcNow;

    public void Revoke(DateTime utcNow) => RevokedAt ??= utcNow;
}
