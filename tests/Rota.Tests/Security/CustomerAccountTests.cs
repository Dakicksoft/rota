using Rota.Domain.Entities;

namespace Rota.Tests.Security;

/// <summary>
/// Müşteri hesabının güvenlik değişmezleri. Bu kurallar bozulursa hesap devralınabilir,
/// o yüzden davranışın kendisi test ediliyor — servis katmanı değil.
/// </summary>
[TestFixture]
public sealed class CustomerAccountTests
{
    private static readonly DateTime Now = new(2026, 8, 6, 12, 0, 0, DateTimeKind.Utc);

    private static CustomerAccount NewAccount() =>
        CustomerAccount.Create(Guid.CreateVersion7(), "Musteri@Ornek.COM", "hash");

    [Test]
    public void Email_is_normalised_on_create()
    {
        // Giriş kimliği büyük/küçük harften bağımsız olmalı; aksi hâlde aynı adresle
        // ikinci bir hesap açılabilirdi.
        Assert.That(NewAccount().Email, Is.EqualTo("musteri@ornek.com"));
    }

    [Test]
    public void Lockout_kicks_in_after_max_failed_attempts()
    {
        var account = NewAccount();

        for (var i = 0; i < CustomerAccount.MaxFailedAttempts - 1; i++)
            account.RegisterFailedLogin(Now);

        Assert.That(account.IsLockedOut(Now), Is.False, "sınırın altında kilit olmamalı");

        account.RegisterFailedLogin(Now);

        Assert.Multiple(() =>
        {
            Assert.That(account.IsLockedOut(Now), Is.True);
            Assert.That(account.CanSignIn(Now), Is.False);
            Assert.That(account.IsLockedOut(Now + CustomerAccount.LockoutDuration.Add(TimeSpan.FromSeconds(1))),
                Is.False, "süre dolunca kilit kendiliğinden kalkmalı");
        });
    }

    [Test]
    public void Successful_login_clears_failed_attempts()
    {
        var account = NewAccount();
        account.RegisterFailedLogin(Now);
        account.RegisterFailedLogin(Now);

        account.RegisterSuccessfulLogin(Now);

        Assert.Multiple(() =>
        {
            Assert.That(account.FailedLoginCount, Is.Zero);
            Assert.That(account.LockoutEndsAt, Is.Null);
            Assert.That(account.LastLoginAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public void Password_reset_token_is_single_use()
    {
        var account = NewAccount();
        account.IssuePasswordReset("token-hash", Now);

        Assert.Multiple(() =>
        {
            Assert.That(account.ResetPassword("token-hash", "yeni-hash", Now), Is.True);
            // Aynı bağlantı ikinci kez çalışmamalı — e-posta kutusuna erişen biri
            // parolayı tekrar tekrar değiştiremesin.
            Assert.That(account.ResetPassword("token-hash", "baska-hash", Now), Is.False);
            Assert.That(account.PasswordHash, Is.EqualTo("yeni-hash"));
        });
    }

    [Test]
    public void Password_reset_rejects_wrong_or_expired_token()
    {
        var account = NewAccount();
        account.IssuePasswordReset("dogru-hash", Now);

        var afterExpiry = Now + CustomerAccount.TokenLifetime + TimeSpan.FromMinutes(1);

        Assert.Multiple(() =>
        {
            Assert.That(account.ResetPassword("yanlis-hash", "x", Now), Is.False, "yanlış jeton");
            Assert.That(account.ResetPassword("dogru-hash", "x", afterExpiry), Is.False, "süresi geçmiş jeton");
            Assert.That(account.PasswordHash, Is.EqualTo("hash"), "parola değişmemeli");
        });
    }

    [Test]
    public void Changing_password_clears_pending_reset_and_lockout()
    {
        var account = NewAccount();
        account.IssuePasswordReset("bekleyen", Now);
        for (var i = 0; i < CustomerAccount.MaxFailedAttempts; i++) account.RegisterFailedLogin(Now);

        account.SetPassword("yeni-hash");

        Assert.Multiple(() =>
        {
            Assert.That(account.IsLockedOut(Now), Is.False, "parola değişince kilit kalkmalı");
            // Parola değiştikten sonra eski sıfırlama bağlantısı da ölmeli.
            Assert.That(account.ResetPassword("bekleyen", "baska", Now), Is.False);
        });
    }

    [Test]
    public void Email_verification_is_single_use_and_expires()
    {
        var account = NewAccount();
        account.IssueEmailVerification("dogrulama", Now);

        Assert.Multiple(() =>
        {
            Assert.That(account.ConfirmEmail("yanlis", Now), Is.False);
            Assert.That(account.ConfirmEmail("dogrulama", Now), Is.True);
            Assert.That(account.EmailVerifiedAt, Is.EqualTo(Now));
            Assert.That(account.ConfirmEmail("dogrulama", Now), Is.False, "jeton tüketilmiş olmalı");
        });
    }

    [Test]
    public void Changing_email_revokes_verified_status()
    {
        var account = NewAccount();
        account.IssueEmailVerification("t", Now);
        account.ConfirmEmail("t", Now);

        account.SetEmail("yeni@ornek.com");

        // Doğrulanmış bir hesap doğrulanmamış bir adrese taşınamaz.
        Assert.Multiple(() =>
        {
            Assert.That(account.Email, Is.EqualTo("yeni@ornek.com"));
            Assert.That(account.EmailVerifiedAt, Is.Null);
        });
    }

    [Test]
    public void Deactivated_account_cannot_sign_in()
    {
        var account = NewAccount();
        account.Deactivate();

        Assert.That(account.CanSignIn(Now), Is.False);

        account.Activate();
        Assert.That(account.CanSignIn(Now), Is.True);
    }

    [Test]
    public void Session_is_unusable_once_expired_or_revoked()
    {
        var session = CustomerSession.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), "hash", Now);

        Assert.Multiple(() =>
        {
            Assert.That(session.IsUsable(Now), Is.True);
            Assert.That(session.IsUsable(Now + CustomerSession.Lifetime + TimeSpan.FromSeconds(1)), Is.False,
                "süresi geçen oturum kabul edilmemeli");
        });

        session.Revoke(Now);
        Assert.That(session.IsUsable(Now), Is.False, "iptal edilen oturum kabul edilmemeli");
    }

    [Test]
    public void Revoking_twice_keeps_the_first_timestamp()
    {
        var session = CustomerSession.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), "hash", Now);
        session.Revoke(Now);
        session.Revoke(Now.AddHours(1));

        // İptal anı denetim izidir; ikinci çağrı onu ileri taşımamalı.
        Assert.That(session.RevokedAt, Is.EqualTo(Now));
    }

    [Test]
    public void Session_truncates_oversized_client_metadata()
    {
        var session = CustomerSession.Create(
            Guid.CreateVersion7(), Guid.CreateVersion7(), "hash", Now,
            userAgent: new string('u', 900), ipAddress: new string('1', 200));

        // Sütun sınırını aşan istemci verisi kaydı patlatmamalı.
        Assert.Multiple(() =>
        {
            Assert.That(session.UserAgent, Has.Length.EqualTo(400));
            Assert.That(session.IpAddress, Has.Length.EqualTo(64));
        });
    }
}
