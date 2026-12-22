using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;

namespace Rota.Tests.Notifications;

[TestFixture]
public sealed class NotificationTemplateRenderTests
{
    private static Dictionary<string, string?> Values(params (string Key, string? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    [Test]
    public void Render_Replaces_Known_Placeholders()
    {
        var result = NotificationTemplate.Render(
            "Sayın {ad}, {takip} numaralı siparişiniz yola çıktı.",
            Values(("ad", "Ahmet Yılmaz"), ("takip", "RT-1001")));

        Assert.That(result, Is.EqualTo("Sayın Ahmet Yılmaz, RT-1001 numaralı siparişiniz yola çıktı."));
    }

    [Test]
    public void Render_Blanks_Unknown_Placeholder_Instead_Of_Leaving_It()
    {
        // Müşteriye "Sayın {ad}" gitmesi, boşluk gitmesinden kötüdür.
        var result = NotificationTemplate.Render("Sayın {ad}, teşekkürler.", Values());

        Assert.That(result, Is.EqualTo("Sayın , teşekkürler."));
    }

    [Test]
    public void Render_Blanks_Null_Value()
    {
        var result = NotificationTemplate.Render("Kod: {kod}.", Values(("kod", null)));

        Assert.That(result, Is.EqualTo("Kod: ."));
    }

    [Test]
    public void Render_Keeps_Unclosed_Brace_As_Literal()
    {
        var result = NotificationTemplate.Render("Tutar 100 TL {eksik", Values());

        Assert.That(result, Is.EqualTo("Tutar 100 TL {eksik"));
    }

    [Test]
    public void Render_Trims_Result()
    {
        var result = NotificationTemplate.Render("  {ad}  ", Values(("ad", "Rota")));

        Assert.That(result, Is.EqualTo("Rota"));
    }

    [Test]
    public void Render_Handles_Empty_Template()
    {
        Assert.That(NotificationTemplate.Render("", Values()), Is.Empty);
    }

    [Test]
    public void Create_Trims_And_Assigns_PublicId()
    {
        var template = NotificationTemplate.Create(
            NotificationEvent.OrderDispatched, NotificationChannel.Sms, "  Yola çıktı  ", "  Bilgi  ");

        Assert.Multiple(() =>
        {
            Assert.That(template.Body, Is.EqualTo("Yola çıktı"));
            Assert.That(template.Subject, Is.EqualTo("Bilgi"));
            Assert.That(template.PublicId, Does.StartWith("ntf_tpl"));
            Assert.That(template.IsActive, Is.True);
        });
    }

    [Test]
    public void Create_Rejects_Empty_Body()
    {
        Assert.Throws<ArgumentException>(() => NotificationTemplate.Create(
            NotificationEvent.Custom, NotificationChannel.Email, "   "));
    }
}

[TestFixture]
public sealed class NotificationLifecycleTests
{
    private static readonly DateTime Now = new(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc);

    private static Notification New() => Notification.Create(
        NotificationEvent.OrderDispatched, NotificationChannel.Sms, "5321234567", "Yola çıktı");

    [Test]
    public void New_Notification_Is_Pending_And_Retryable()
    {
        var notification = New();

        Assert.Multiple(() =>
        {
            Assert.That(notification.Status, Is.EqualTo(NotificationStatus.Pending));
            Assert.That(notification.Attempts, Is.Zero);
            Assert.That(notification.CanRetry, Is.True);
            Assert.That(notification.PublicId, Does.StartWith("ntf"));
        });
    }

    [Test]
    public void MarkSent_Clears_Error_And_Stamps_Time()
    {
        var notification = New();
        notification.MarkFailed("ağ hatası");
        notification.MarkSent(Now, "msg-42");

        Assert.Multiple(() =>
        {
            Assert.That(notification.Status, Is.EqualTo(NotificationStatus.Sent));
            Assert.That(notification.SentAt, Is.EqualTo(Now));
            Assert.That(notification.ProviderMessageId, Is.EqualTo("msg-42"));
            Assert.That(notification.Error, Is.Null);
            Assert.That(notification.Attempts, Is.EqualTo(2));
        });
    }

    [Test]
    public void MarkFailed_Stays_Pending_Until_Attempts_Exhausted()
    {
        var notification = New();

        notification.MarkFailed("1");
        Assert.That(notification.Status, Is.EqualTo(NotificationStatus.Pending));

        notification.MarkFailed("2");
        Assert.That(notification.Status, Is.EqualTo(NotificationStatus.Pending));

        notification.MarkFailed("3");
        Assert.Multiple(() =>
        {
            Assert.That(notification.Attempts, Is.EqualTo(Notification.MaxAttempts));
            Assert.That(notification.Status, Is.EqualTo(NotificationStatus.Failed));
            Assert.That(notification.CanRetry, Is.False);
        });
    }

    [Test]
    public void MarkFailed_Permanent_Fails_Immediately()
    {
        // Geçersiz numaraya üç kez SMS denemek boşa maliyet.
        var notification = New();
        notification.MarkFailed("geçersiz numara", permanent: true);

        Assert.Multiple(() =>
        {
            Assert.That(notification.Status, Is.EqualTo(NotificationStatus.Failed));
            Assert.That(notification.Attempts, Is.EqualTo(1));
            Assert.That(notification.CanRetry, Is.False);
        });
    }

    [Test]
    public void MarkFailed_Truncates_Long_Error()
    {
        var notification = New();
        notification.MarkFailed(new string('x', 900));

        Assert.That(notification.Error, Has.Length.EqualTo(512));
    }

    [Test]
    public void MarkSkipped_Is_Not_Retryable()
    {
        var notification = New();
        notification.MarkSkipped("telefon yok");

        Assert.Multiple(() =>
        {
            Assert.That(notification.Status, Is.EqualTo(NotificationStatus.Skipped));
            Assert.That(notification.CanRetry, Is.False);
            Assert.That(notification.Error, Is.EqualTo("telefon yok"));
        });
    }

    [Test]
    public void MarkRead_Keeps_First_Timestamp()
    {
        var notification = New();
        notification.MarkRead(Now);
        notification.MarkRead(Now.AddHours(5));

        Assert.That(notification.ReadAt, Is.EqualTo(Now));
    }

    [Test]
    public void Create_Rejects_Empty_Recipient()
    {
        Assert.Throws<ArgumentException>(() => Notification.Create(
            NotificationEvent.Custom, NotificationChannel.Sms, "  ", "gövde"));
    }
}

[TestFixture]
public sealed class NotificationPreferenceTests
{
    [Test]
    public void Sms_Default_Is_On_Only_For_Events_Customers_Expect()
    {
        // SMS ücretli: her durum değişikliğinde atmak hem maliyet hem rahatsızlık.
        NotificationEvent[] smsOn =
        [
            NotificationEvent.OrderDispatched, NotificationEvent.OrderCompleted,
            NotificationEvent.DelayNotice, NotificationEvent.DeliveryReminder,
            NotificationEvent.DriverAssigned,
        ];

        foreach (var e in Enum.GetValues<NotificationEvent>())
        {
            var (_, sms, _, _) = NotificationPreference.Defaults(e);
            Assert.That(sms, Is.EqualTo(smsOn.Contains(e)), $"{e} için SMS varsayılanı beklenenden farklı");
        }
    }

    [Test]
    public void InApp_Default_Is_Always_On()
    {
        foreach (var e in Enum.GetValues<NotificationEvent>())
        {
            var (_, _, _, inApp) = NotificationPreference.Defaults(e);
            Assert.That(inApp, Is.True, $"{e} için uygulama içi kapalı");
        }
    }

    [Test]
    public void DriverAssigned_Does_Not_Default_To_Email()
    {
        // Sürücü sahada: e-posta okumaz, SMS ve push yeter.
        var (email, sms, push, _) = NotificationPreference.Defaults(NotificationEvent.DriverAssigned);

        Assert.Multiple(() =>
        {
            Assert.That(email, Is.False);
            Assert.That(sms, Is.True);
            Assert.That(push, Is.True);
        });
    }

    [Test]
    public void IsEnabled_Maps_Channel_To_Flag()
    {
        var preference = NotificationPreference.Create(
            NotificationEvent.Custom, emailEnabled: true, smsEnabled: false,
            pushEnabled: true, inAppEnabled: false);

        Assert.Multiple(() =>
        {
            Assert.That(preference.IsEnabled(NotificationChannel.Email), Is.True);
            Assert.That(preference.IsEnabled(NotificationChannel.Sms), Is.False);
            Assert.That(preference.IsEnabled(NotificationChannel.Push), Is.True);
            Assert.That(preference.IsEnabled(NotificationChannel.InApp), Is.False);
        });
    }

    [Test]
    public void Update_Overwrites_All_Channels()
    {
        var preference = NotificationPreference.Create(NotificationEvent.OrderCreated);
        preference.Update(emailEnabled: false, smsEnabled: true, pushEnabled: true, inAppEnabled: true);

        Assert.Multiple(() =>
        {
            Assert.That(preference.EmailEnabled, Is.False);
            Assert.That(preference.SmsEnabled, Is.True);
            Assert.That(preference.PushEnabled, Is.True);
        });
    }
}

[TestFixture]
public sealed class SmsPhoneNormalizationTests
{
    [TestCase("5321234567", "5321234567")]
    [TestCase("05321234567", "5321234567")]
    [TestCase("+905321234567", "5321234567")]
    [TestCase("00905321234567", "5321234567")]
    [TestCase("905321234567", "5321234567")]
    [TestCase("0532 123 45 67", "5321234567")]
    [TestCase("(0532) 123-45-67", "5321234567")]
    [TestCase("+90 (532) 123 45 67", "5321234567")]
    public void Normalizes_Common_Turkish_Formats(string input, string expected)
    {
        Assert.That(ISmsService.NormalizePhone(input), Is.EqualTo(expected));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("2121234567")]      // sabit hat — cep değil
    [TestCase("532123456")]       // eksik hane
    [TestCase("53212345678")]     // fazla hane
    [TestCase("abc")]
    [TestCase("+1 415 555 0100")] // yurt dışı
    public void Rejects_Invalid_Numbers(string? input)
    {
        Assert.That(ISmsService.NormalizePhone(input), Is.Null);
    }
}
