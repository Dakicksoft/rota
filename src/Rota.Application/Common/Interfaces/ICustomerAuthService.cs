namespace Rota.Application.Common.Interfaces;

/// <summary>Giriş/kayıt sonucu. Başarısızlıkta <see cref="Error"/> kullanıcıya gösterilebilir bir mesajdır.</summary>
public sealed record CustomerAuthResult(
    bool Succeeded,
    string? Error = null,
    Guid? CustomerAccountId = null,
    Guid? ContactId = null,
    string? Token = null,
    DateTime? ExpiresAt = null,
    string? Name = null,
    string? Email = null,
    bool EmailVerified = false,
    /// <summary>
    /// Kayıtta üretilen e-posta doğrulama jetonu. Yalnızca uç noktaya (doğrulama bağlantısını
    /// e-postayla göndersin diye) verilir — API yanıtına <b>asla</b> konmaz.
    /// </summary>
    string? VerificationToken = null)
{
    public static CustomerAuthResult Fail(string error) => new(false, error);
}

/// <summary>Jeton doğrulamasının sonucu — kimlik doğrulama şeması bunu kullanır.</summary>
/// <param name="StoreId">
/// Oturumun açıldığı mağaza. Kurumsal portal oturumlarında <c>null</c> — portal bir
/// mağazaya değil şirkete bağlı ve bir şirketin hiç mağazası olmayabilir.
/// </param>
public sealed record CustomerSessionInfo(
    Guid CustomerAccountId, Guid ContactId, Guid CompanyId, Guid? StoreId,
    string Name, string Email, bool EmailVerified);

/// <summary>Operatörün panelden gördüğü hesap durumu.</summary>
public sealed record CustomerAccountStatus(
    Guid Id, Guid ContactId, string Email, bool IsActive, bool EmailVerified,
    DateTime? LastLoginAt, DateTime? LockedUntil, int ActiveSessions);

/// <summary>
/// Storefront müşterilerinin kimlik doğrulaması. Panel kullanıcıları (ASP.NET Identity) ile
/// tamamen ayrı bir dünya: müşteri hiçbir koşulda panel iznine sahip olmaz.
///
/// <para>Tüm metotlar <b>şirket kapsamı</b> alır (mağaza anahtarından gelir) — bir kiracının
/// müşterisi başka kiracıda oturum açamaz.</para>
/// </summary>
public interface ICustomerAuthService
{
    /// <summary>Vitrinden self-servis kayıt. Aynı e-posta varsa hesabı ele geçirmeye izin verilmez.</summary>
    Task<CustomerAuthResult> RegisterAsync(
        Guid companyId, Guid storeId, string email, string password, string name,
        string? phone = null, string? userAgent = null, string? ipAddress = null,
        CancellationToken ct = default);

    Task<CustomerAuthResult> LoginAsync(
        Guid companyId, Guid storeId, string email, string password,
        string? userAgent = null, string? ipAddress = null, CancellationToken ct = default);

    /// <summary>
    /// Kurumsal portal girişi — kapsam mağaza değil şirket.
    ///
    /// <para>Doğrulama kuralları vitrinle aynı (kilitlenme, askıya alınmış hesap, özet
    /// yükseltme); tek fark açılan oturumun bir mağazaya bağlanmaması. Böylece portal
    /// jetonu vitrin uçlarında, vitrin jetonu portal uçlarında kullanılamıyor.</para>
    /// </summary>
    Task<CustomerAuthResult> LoginToPortalAsync(
        Guid companyId, string email, string password,
        string? userAgent = null, string? ipAddress = null, CancellationToken ct = default);

    /// <summary>Sunulan jetonu doğrular. Geçersiz/süresi geçmiş/iptal edilmişse <c>null</c>.</summary>
    Task<CustomerSessionInfo?> ValidateTokenAsync(string token, Guid storeId, CancellationToken ct = default);

    /// <summary>
    /// Portal jetonunu doğrular. Mağazaya bağlı bir oturum buraya kabul edilmez:
    /// vitrinde alınmış bir jetonla sevkiyat ve fatura verisine ulaşılmamalı.
    /// </summary>
    Task<CustomerSessionInfo?> ValidatePortalTokenAsync(
        string token, Guid companyId, CancellationToken ct = default);

    Task LogoutAsync(string token, CancellationToken ct = default);

    Task<CustomerAuthResult> ChangePasswordAsync(
        Guid customerAccountId, string currentPassword, string newPassword, CancellationToken ct = default);

    /// <summary>
    /// Sıfırlama bağlantısı üretir. <b>Hesabın varlığını sızdırmamak için</b> e-posta bulunamasa da
    /// başarı döner; jeton yalnızca hesap varsa üretilir.
    /// </summary>
    Task<string?> RequestPasswordResetAsync(Guid companyId, string email, CancellationToken ct = default);

    Task<CustomerAuthResult> ResetPasswordAsync(
        Guid companyId, string email, string token, string newPassword, CancellationToken ct = default);

    Task<CustomerAuthResult> ConfirmEmailAsync(
        Guid companyId, string email, string token, CancellationToken ct = default);

    /// <summary>Doğrulama e-postasını yeniden üretir (jeton döner).</summary>
    Task<string?> ResendEmailVerificationAsync(Guid companyId, string email, CancellationToken ct = default);

    // ── Operatör (panel) tarafı ─────────────────────────────────────────────────

    /// <summary>Panelden mevcut bir kişiye giriş hesabı açar; üretilen geçici parolayı döner.</summary>
    Task<CustomerAuthResult> CreateAccountForContactAsync(
        Guid contactId, string? email = null, string? password = null, CancellationToken ct = default);

    /// <summary>Operatörün parolayı sıfırlaması — verilmezse rastgele üretilir ve döner.</summary>
    Task<CustomerAuthResult> SetPasswordAsync(Guid customerAccountId, string? password = null, CancellationToken ct = default);

    Task<bool> SetActiveAsync(Guid customerAccountId, bool isActive, CancellationToken ct = default);

    Task<bool> ClearLockoutAsync(Guid customerAccountId, CancellationToken ct = default);

    /// <summary>Müşterinin tüm oturumlarını kapatır (parola sızıntısı, cihaz kaybı).</summary>
    Task<int> RevokeAllSessionsAsync(Guid customerAccountId, CancellationToken ct = default);

    Task<CustomerAccountStatus?> GetStatusByContactAsync(Guid contactId, CancellationToken ct = default);
}
