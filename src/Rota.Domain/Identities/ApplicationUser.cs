// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.


using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Microsoft.AspNetCore.Identity;

namespace Rota.Domain.Identities;

public class ApplicationUser : IdentityUser<Guid>, IAuditableEntity
{
    public ApplicationUser()
    {
        UserClaims = new HashSet<ApplicationUserClaim>();
        UserRoles = new HashSet<ApplicationUserRole>();
        Logins = new HashSet<ApplicationUserLogin>();
        Tokens = new HashSet<ApplicationUserToken>();
        Passkeys = new HashSet<ApplicationUserPasskey>();
    }

    // ── Identity ─────────────────────────────────────────────────────────────

    public string FirstName { get;  set; } = null!;
    public string LastName { get;  set; } = null!;
    
    public string? Provider { get; set; } = "Local";
    public string? AvatarUrl { get; set; }
    public string? RefreshToken { get; set; }
    public DateTime RefreshTokenExpiryTime { get; set; }

    public string? TimeZoneId { get; set; }
    public DateTime? Created { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime? LastModified { get; set; }
    public Guid? LastModifiedBy { get; set; }

    // ── Ticari ileti rızası (6563 sayılı Kanun) ──────────────────────────────
    // Bu alanlar rızanın ALINDIĞINA dair kanıttır. 6563 sayılı Elektronik Ticaretin
    // Düzenlenmesi Hakkında Kanun kapsamında rızanın ispat yükü hizmet sağlayıcıdadır.

    /// <summary>Kullanıcının kayıt formunda ticari iletiye açık rıza verdiği an. null ise rıza yok.</summary>
    public DateTime? NewsletterConsentAt { get; set; }

    /// <summary>Rızanın alındığı IP adresi. İspat gücünü artırır; KVKK aydınlatma metninde belirtilmelidir.</summary>
    public string? NewsletterConsentIp { get; set; }

    // ── Durum ────────────────────────────────────────────────────────────────
    public bool IsActive { get; private set; } = true;
    public string? Company { get; private set; }

    /// <summary>
    /// Hesap, yöneticinin ürettiği geçici bir parolayla açıldı ve kullanıcı onu henüz
    /// değiştirmedi.
    ///
    /// <para>Geçici parolayı üreten yönetici o parolayı biliyor; bayrak kalktığı sürece
    /// oturum yalnızca parola değiştirmeye yetiyor. Bayrak olmasaydı sürücü, yöneticinin
    /// bildiği bir parolayla süresiz çalışabilirdi.</para>
    /// </summary>
    public bool MustChangePassword { get; private set; }
    
    // ── LLM Provider ─────────────────────────────────────────────────────────
    public LLMProvider? LLMProvider { get;  set; }
    public string? LLMModelName { get; set; }

    public string? LlmApiKey { get; set; }
    

    // ── İlişkiler ────────────────────────────────────────────────────────────
    public virtual ICollection<ApplicationUserClaim> UserClaims { get; set; }
    public virtual ICollection<ApplicationUserRole> UserRoles { get; set; }
    public virtual ICollection<ApplicationUserLogin> Logins { get; set; }
    public virtual ICollection<ApplicationUserToken> Tokens { get; set; }
    public virtual ICollection<ApplicationUserPasskey> Passkeys { get; set; }

    // ── Profil yönetimi ──────────────────────────────────────────────────────

    public void UpdateProfile(string firstName,string lastName, string? phoneNumber = null, string? company = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(firstName);
        ArgumentException.ThrowIfNullOrWhiteSpace(lastName);
        FirstName = firstName.Trim();
        LastName = lastName.Trim();
        PhoneNumber = phoneNumber?.Trim();
        Company = company?.Trim();
        LastModified = DateTime.UtcNow;
    }

    public void RecordLogin()
    {
        LastModified = DateTime.UtcNow;
    }

    /// <summary>
    /// Hesabı askıya alır. Yeni girişler <c>ApplicationSignInManager</c> tarafından
    /// reddediliyor; açık oturumlar da <see cref="InvalidateSessions"/> ile düşüyor —
    /// damga olmadan askıya alma, kullanıcının elindeki çerez ya da jeton süresi dolana
    /// kadar hiçbir şey ifade etmezdi.
    /// </summary>
    public void Deactivate()
    {
        IsActive = false;
        InvalidateSessions();
    }

    /// <summary>
    /// Açık oturumları geçersizleştirir: güvenlik damgası değişince
    /// <c>SecurityStampValidator</c> bir sonraki doğrulamada oturumu tazelemek yerine
    /// reddediyor, taşıyıcı jetonun yenilenmesi de aynı anda kesiliyor.
    ///
    /// <para>Yetki değiştiren her işlemde çağrılmalı: talepler (şirket, izinler) giriş
    /// anında principal'a basılıyor ve sonradan kendiliğinden değişmiyor. Damga
    /// dokunulmazsa kullanıcı, artık sahip olmadığı yetkilerle çalışmaya devam eder.</para>
    /// </summary>
    public void InvalidateSessions()
    {
        SecurityStamp = Guid.NewGuid().ToString("N");
        LastModified = DateTime.UtcNow;
    }

    public void Activate()
    {
        IsActive = true;
        LastModified = DateTime.UtcNow;
    }

    /// <summary>Geçici parola verildi — kullanıcı ilk girişte kendi parolasını kurmalı.</summary>
    public void RequirePasswordChange()
    {
        MustChangePassword = true;
        LastModified = DateTime.UtcNow;
    }

    /// <summary>Kullanıcı kendi parolasını belirledi; geçici parola kısıtı kalkar.</summary>
    public void PasswordChanged()
    {
        MustChangePassword = false;
        LastModified = DateTime.UtcNow;
    }
}
