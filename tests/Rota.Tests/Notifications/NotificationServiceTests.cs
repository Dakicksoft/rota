using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Infrastructure.Notifications;
using InfraNotificationService = Rota.Infrastructure.Notifications.NotificationService;

namespace Rota.Tests.Notifications;

/// <summary>
/// Bildirim akışının uçtan uca davranışı: tercih süzgeci, şablon seçimi, kanal başına
/// hata yalıtımı ve SMS sağlayıcısı kapalıyken atlama.
/// </summary>
[TestFixture]
public sealed class NotificationServiceTests
{
    private static readonly DateTime Now = new(2026, 5, 20, 8, 30, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => NotificationServiceTests.Now;
    }

    private sealed class RecordingSmsService(bool configured = true, SmsResult? result = null) : ISmsService
    {
        public List<(string Phone, string Message)> Sent { get; } = new();

        public bool IsConfigured { get; } = configured;

        public Task<SmsResult> SendAsync(string phoneNumber, string message, CancellationToken ct = default)
        {
            Sent.Add((phoneNumber, message));
            return Task.FromResult(result ?? new SmsResult(true, "sms-1"));
        }
    }

    private sealed class RecordingEmailService(bool throws = false) : IEmailService
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = new();

        public Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default)
        {
            if (throws) throw new InvalidOperationException("SMTP kapalı");
            Sent.Add((toEmail, subject, htmlBody));
            return Task.CompletedTask;
        }

        public Task SendAlertEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task SendWelcomeEmailAsync(string toEmail, string fullName, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task SendPasswordResetEmailAsync(string toEmail, string resetLink, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task SendCustomerEmailVerificationAsync(
            string toEmail, string storeName, string verificationLink, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task SendCustomerAccountCreatedAsync(
            string toEmail, string storeName, string temporaryPassword, string signInLink,
            CancellationToken ct = default) => Task.CompletedTask;
    }

    private TestApplicationDbContext _db = null!;

    [SetUp]
    public void SetUp() => _db = TestApplicationDbContext.CreateInMemory();

    [TearDown]
    public void TearDown() => _db.Dispose();

    private InfraNotificationService Service(ISmsService sms, IEmailService? email = null) =>
        new(_db, email ?? new RecordingEmailService(), sms, new FixedClock(),
            NullLogger<InfraNotificationService>.Instance);

    /// <summary>
    /// Uygulama içi ve push bildiriminin adresi kişi/kullanıcı kimliğidir; kimliği olmayan
    /// alıcıda o iki kanal doğal olarak atlanır. Testlerin çoğu kimlikli alıcıyla çalışır.
    /// </summary>
    private static NotificationRecipient Customer(
        string? email = "musteri@ornek.com", string? phone = "0532 123 45 67", Guid? contactId = null) =>
        new(email, phone, ContactId: contactId ?? Guid.CreateVersion7(), Name: "Ayşe Demir");

    private static Dictionary<string, string?> Values() =>
        new() { ["ad"] = "Ayşe Demir", ["takip"] = "RT-2026", ["siparis"] = "order_abc" };

    [Test]
    public async Task Uses_Default_Channels_When_No_Preference_Saved()
    {
        // OrderDispatched varsayılanı: dört kanal da açık.
        var sms = new RecordingSmsService();
        var email = new RecordingEmailService();

        var result = await Service(sms, email).NotifyAsync(
            NotificationEvent.OrderDispatched, Customer(), Values());

        var records = await _db.Notifications.ToListAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.Sent, Is.EqualTo(4));
            Assert.That(result.Failed, Is.Zero);
            Assert.That(records, Has.Count.EqualTo(4));
            Assert.That(sms.Sent, Has.Count.EqualTo(1));
            Assert.That(email.Sent, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Saved_Preference_Overrides_Defaults()
    {
        _db.NotificationPreferences.Add(NotificationPreference.Create(
            NotificationEvent.OrderDispatched, emailEnabled: false, smsEnabled: false,
            pushEnabled: false, inAppEnabled: true));
        await _db.SaveChangesAsync();

        var sms = new RecordingSmsService();
        var result = await Service(sms).NotifyAsync(
            NotificationEvent.OrderDispatched, Customer(), Values());

        Assert.Multiple(() =>
        {
            Assert.That(result.Sent, Is.EqualTo(1));
            Assert.That(sms.Sent, Is.Empty, "SMS kapatıldığı hâlde gönderildi");
        });
    }

    [Test]
    public async Task Sms_Is_Skipped_When_Provider_Not_Configured()
    {
        // Geliştirme ortamında SMS kredisi harcanmamalı ama kayıt yine tutulmalı.
        var sms = new RecordingSmsService(configured: false);

        var result = await Service(sms).NotifyAsync(
            NotificationEvent.OrderDispatched, Customer(), Values());

        var smsRecord = await _db.Notifications.SingleAsync(n => n.Channel == NotificationChannel.Sms);

        Assert.Multiple(() =>
        {
            Assert.That(smsRecord.Status, Is.EqualTo(NotificationStatus.Skipped));
            Assert.That(result.Skipped, Is.EqualTo(1));
            Assert.That(result.Sent, Is.EqualTo(3));
            Assert.That(sms.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task Missing_Contact_Detail_Skips_Only_That_Channel()
    {
        var sms = new RecordingSmsService();

        var result = await Service(sms).NotifyAsync(
            NotificationEvent.OrderDispatched, Customer(email: null), Values());

        Assert.Multiple(() =>
        {
            Assert.That(result.Skipped, Is.EqualTo(1));
            Assert.That(result.Notes, Has.Some.Contains("Email"));
            Assert.That(sms.Sent, Has.Count.EqualTo(1), "e-posta yokluğu SMS'i engellememeli");
        });
    }

    [Test]
    public async Task Recipient_Without_Identity_Gets_Only_Email_And_Sms()
    {
        // Uygulama içi/push bildirimin gösterileceği bir hesap yoksa o kanallar atlanır.
        var sms = new RecordingSmsService();
        var result = await Service(sms).NotifyAsync(
            NotificationEvent.OrderDispatched,
            new NotificationRecipient("musteri@ornek.com", "05321234567", Name: "Ayşe Demir"),
            Values());

        Assert.Multiple(() =>
        {
            Assert.That(result.Sent, Is.EqualTo(2));
            Assert.That(result.Skipped, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Email_Failure_Does_Not_Block_Sms()
    {
        // SMTP çökse bile müşteri SMS'ini almalı.
        var sms = new RecordingSmsService();
        var result = await Service(sms, new RecordingEmailService(throws: true)).NotifyAsync(
            NotificationEvent.OrderDispatched, Customer(), Values());

        var emailRecord = await _db.Notifications.SingleAsync(n => n.Channel == NotificationChannel.Email);

        Assert.Multiple(() =>
        {
            Assert.That(result.Failed, Is.EqualTo(1));
            Assert.That(emailRecord.Status, Is.EqualTo(NotificationStatus.Pending), "ilk hata sonrası kuyrukta kalmalı");
            Assert.That(emailRecord.Attempts, Is.EqualTo(1));
            Assert.That(sms.Sent, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Sms_Uses_Normalized_Phone_And_Short_Default_Template()
    {
        var sms = new RecordingSmsService();
        await Service(sms).NotifyAsync(NotificationEvent.OrderDispatched, Customer(), Values());

        var (phone, message) = sms.Sent.Single();

        Assert.Multiple(() =>
        {
            Assert.That(phone, Is.EqualTo("5321234567"));
            Assert.That(message, Is.EqualTo("Siparişiniz yola çıktı. Takip: RT-2026"));
            Assert.That(message, Has.Length.LessThanOrEqualTo(70), "tek parça SMS sınırı aşıldı");
        });
    }

    [Test]
    public async Task Custom_Template_Wins_Over_Default()
    {
        _db.NotificationTemplates.Add(NotificationTemplate.Create(
            NotificationEvent.OrderDispatched, NotificationChannel.Sms,
            "{ad}, kargonuz yolda. Kod {takip}"));
        await _db.SaveChangesAsync();

        var sms = new RecordingSmsService();
        await Service(sms).NotifyAsync(NotificationEvent.OrderDispatched, Customer(), Values());

        Assert.That(sms.Sent.Single().Message, Is.EqualTo("Ayşe Demir, kargonuz yolda. Kod RT-2026"));
    }

    [Test]
    public async Task Inactive_Template_Falls_Back_To_Default()
    {
        var template = NotificationTemplate.Create(
            NotificationEvent.OrderDispatched, NotificationChannel.Sms, "pasif metin");
        template.SetActive(false);
        _db.NotificationTemplates.Add(template);
        await _db.SaveChangesAsync();

        var sms = new RecordingSmsService();
        await Service(sms).NotifyAsync(NotificationEvent.OrderDispatched, Customer(), Values());

        Assert.That(sms.Sent.Single().Message, Does.StartWith("Siparişiniz yola çıktı"));
    }

    [Test]
    public async Task Permanent_Sms_Failure_Is_Not_Retried()
    {
        var sms = new RecordingSmsService(result: SmsResult.Permanent("geçersiz numara"));
        await Service(sms).NotifyAsync(NotificationEvent.OrderDispatched, Customer(), Values());

        var retried = await Service(sms).RetryPendingAsync();

        Assert.Multiple(() =>
        {
            Assert.That(retried.Sent, Is.Zero);
            Assert.That(retried.Failed, Is.Zero, "kalıcı hata yeniden denenmemeli");
            Assert.That(sms.Sent, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Transient_Sms_Failure_Is_Retried_And_Can_Succeed()
    {
        var failing = new RecordingSmsService(result: SmsResult.Transient("sağlayıcı yanıt vermedi"));
        await Service(failing).NotifyAsync(NotificationEvent.OrderDispatched, Customer(), Values());

        var recovered = new RecordingSmsService();
        var retried = await Service(recovered).RetryPendingAsync();

        var record = await _db.Notifications.SingleAsync(n => n.Channel == NotificationChannel.Sms);

        Assert.Multiple(() =>
        {
            Assert.That(retried.Sent, Is.EqualTo(1));
            Assert.That(record.Status, Is.EqualTo(NotificationStatus.Sent));
            Assert.That(record.Attempts, Is.EqualTo(2));
            Assert.That(recovered.Sent, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Notification_Carries_Source_Reference()
    {
        var orderId = Guid.CreateVersion7();
        var sms = new RecordingSmsService();

        await Service(sms).NotifyAsync(
            NotificationEvent.OrderCompleted, Customer(), Values(), orderId, "order");

        var records = await _db.Notifications.ToListAsync();

        Assert.That(records, Has.All.Matches<Notification>(
            n => n.SourceId == orderId && n.SourceType == "order"));
    }

    [Test]
    public async Task Company_Is_Resolved_From_Contact_For_Background_Sends()
    {
        // Kiracı interceptor'ı arka plan işlerinde çalışmaz; kayıt kiracısız kalmamalı.
        var companyId = Guid.CreateVersion7();
        var contact = Contact.Create("Ayşe Demir", email: "musteri@ornek.com", phone: "05321234567");
        contact.CompanyId = companyId;
        _db.Contacts.Add(contact);
        await _db.SaveChangesAsync();

        await Service(new RecordingSmsService()).NotifyAsync(
            NotificationEvent.OrderCompleted,
            new NotificationRecipient(contact.Email, contact.Phone, ContactId: contact.Id, Name: contact.Name),
            Values());

        var records = await _db.Notifications.ToListAsync();

        Assert.That(records, Has.All.Matches<Notification>(n => n.CompanyId == companyId));
    }

    // ── Panel kullanıcısına bildirim ─────────────────────────────────────────
    // Çandaki rozetin kaynağı bu yol. Müşteri gönderiminden ayrı: ücretli kanal
    // kullanılmaz, adres yerine kullanıcının kimliği yazılır.

    [Test]
    public async Task NotifyUsers_WritesOneInAppRecordPerUser()
    {
        var companyId = Guid.CreateVersion7();
        Guid[] users = [Guid.CreateVersion7(), Guid.CreateVersion7()];

        var written = await Service(new RecordingSmsService()).NotifyUsersAsync(
            companyId, users, NotificationEvent.Custom, "Sipariş 40 dakika gecikti.");

        var records = await _db.Notifications.ToListAsync();

        Assert.Multiple(() =>
        {
            Assert.That(written, Is.EqualTo(2));
            Assert.That(records, Has.Count.EqualTo(2));
            Assert.That(records.Select(r => r.UserId), Is.EquivalentTo(users.Cast<Guid?>()));
            Assert.That(records, Has.All.Matches<Notification>(
                n => n.Channel == NotificationChannel.InApp && n.CompanyId == companyId));
        });
    }

    [Test]
    public async Task NotifyUsers_DoesNotUseChargeableChannels()
    {
        // Panel bildirimi SMS'e dönüşürse her uyarı para yakar.
        var sms = new RecordingSmsService();
        var email = new RecordingEmailService();

        await Service(sms, email).NotifyUsersAsync(
            Guid.CreateVersion7(), [Guid.CreateVersion7()], NotificationEvent.Custom, "deneme");

        Assert.Multiple(() =>
        {
            Assert.That(sms.Sent, Is.Empty);
            Assert.That(email.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task NotifyUsers_MarksSentSoRetryDoesNotPickItUp()
    {
        // Uygulama içi bildirimde "gönderim" satırın yazılmasıdır; kuyrukta bırakılırsa
        // yeniden deneme işi onu sonsuza kadar toplamaya çalışır.
        await Service(new RecordingSmsService()).NotifyUsersAsync(
            Guid.CreateVersion7(), [Guid.CreateVersion7()], NotificationEvent.Custom, "deneme");

        var record = await _db.Notifications.SingleAsync();

        Assert.That(record.Status, Is.EqualTo(NotificationStatus.Sent));
        Assert.That(record.CanRetry, Is.False);
    }

    [Test]
    public async Task NotifyUsers_HonoursTheInAppPreference()
    {
        var companyId = Guid.CreateVersion7();
        var preference = NotificationPreference.Create(
            NotificationEvent.Custom, emailEnabled: false, smsEnabled: false,
            pushEnabled: false, inAppEnabled: false);
        preference.CompanyId = companyId;
        _db.NotificationPreferences.Add(preference);
        await _db.SaveChangesAsync();

        var written = await Service(new RecordingSmsService()).NotifyUsersAsync(
            companyId, [Guid.CreateVersion7()], NotificationEvent.Custom, "deneme");

        Assert.That(written, Is.Zero);
        Assert.That(await _db.Notifications.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task NotifyUsers_IgnoresAnotherCompanysPreference()
    {
        // Arka plan işinde kiracı süzgeci kapalı; filtresiz bir okuma başka şirketin
        // tercihini uygulayıp bildirimi sessizce yutardı.
        var mine = Guid.CreateVersion7();
        var theirs = NotificationPreference.Create(
            NotificationEvent.Custom, emailEnabled: false, smsEnabled: false,
            pushEnabled: false, inAppEnabled: false);
        theirs.CompanyId = Guid.CreateVersion7();
        _db.NotificationPreferences.Add(theirs);
        await _db.SaveChangesAsync();

        var written = await Service(new RecordingSmsService()).NotifyUsersAsync(
            mine, [Guid.CreateVersion7()], NotificationEvent.Custom, "deneme");

        Assert.That(written, Is.EqualTo(1));
    }

    [Test]
    public async Task NotifyUsers_WritesOnceForAUserListedTwice()
    {
        // Alıcı listesi rollerden birleşiyor; bir kişi birden fazla rolde olabilir.
        var userId = Guid.CreateVersion7();

        var written = await Service(new RecordingSmsService()).NotifyUsersAsync(
            Guid.CreateVersion7(), [userId, userId], NotificationEvent.Custom, "deneme");

        Assert.That(written, Is.EqualTo(1));
        Assert.That(await _db.Notifications.CountAsync(), Is.EqualTo(1));
    }
}
