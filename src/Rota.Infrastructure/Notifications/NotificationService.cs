using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Notifications;

/// <summary>
/// Olay bazlı bildirim gönderimi.
///
/// <para><b>Şablon yoksa gönderim durmaz:</b> yerleşik varsayılan metinler devreye girer.
/// Operasyon ekibi şablonu sonradan özelleştirebilir ama bu yapılana kadar müşteri
/// bilgilendirmesi çalışmalıdır.</para>
///
/// <para><b>Kanal hatası diğerlerini engellemez:</b> SMS kredisi bittiyse e-posta yine
/// gider. Her kanal kendi kaydını tutar.</para>
/// </summary>
public sealed class NotificationService(
    IApplicationDbContext db,
    IEmailService email,
    ISmsService sms,
    IDateTime dateTime,
    ILogger<NotificationService> logger) : INotificationService
{
    public async Task<NotificationResult> NotifyAsync(
        NotificationEvent notificationEvent, NotificationRecipient recipient,
        IReadOnlyDictionary<string, string?> values,
        Guid? sourceId = null, string? sourceType = null, CancellationToken ct = default)
    {
        var notes = new List<string>();
        int sent = 0, skipped = 0, failed = 0;

        var preference = await db.NotificationPreferences.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Event == notificationEvent, ct);

        var templates = await db.NotificationTemplates.AsNoTracking()
            .Where(t => t.Event == notificationEvent && t.IsActive)
            .ToListAsync(ct);

        var companyId = await ResolveCompanyIdAsync(recipient, ct);

        foreach (var channel in Enum.GetValues<NotificationChannel>())
        {
            if (!IsChannelEnabled(preference, notificationEvent, channel)) continue;

            var address = AddressFor(channel, recipient);
            if (address is null)
            {
                skipped++;
                notes.Add($"{channel}: iletişim bilgisi yok.");
                continue;
            }

            var template = templates.FirstOrDefault(t => t.Channel == channel);
            var (subject, body) = Render(template, notificationEvent, channel, values);

            var notification = Notification.Create(
                notificationEvent, channel, address, body, subject,
                recipient.UserId, recipient.ContactId, sourceId, sourceType);

            notification.CompanyId = companyId;
            db.Notifications.Add(notification);

            var delivered = await DispatchAsync(notification, ct);
            if (delivered) sent++;
            else if (notification.Status == NotificationStatus.Skipped) skipped++;
            else failed++;
        }

        await db.SaveChangesAsync(ct);
        return new NotificationResult(sent, skipped, failed, notes);
    }

    public async Task<NotificationResult> NotifyOrderAsync(
        Guid orderId, NotificationEvent notificationEvent, CancellationToken ct = default)
    {
        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.Id, o.PublicId, o.CustomerId, o.CustomerType, o.Status, o.TrackingNumberId })
            .FirstOrDefaultAsync(ct);

        if (order is null)
            return new NotificationResult(0, 0, 0, ["Sipariş bulunamadı."]);

        if (order.CustomerId is not { } customerId)
            return new NotificationResult(0, 1, 0, ["Siparişin müşterisi yok."]);

        var contact = await db.Contacts.AsNoTracking()
            .Where(c => c.Id == customerId)
            .Select(c => new { c.Id, c.Name, c.Email, c.Phone })
            .FirstOrDefaultAsync(ct);

        if (contact is null)
            return new NotificationResult(0, 1, 0, ["Müşteri kaydı bulunamadı."]);

        var tracking = order.TrackingNumberId is { } tid
            ? await db.TrackingNumbers.AsNoTracking()
                .Where(t => t.Id == tid).Select(t => t.Code).FirstOrDefaultAsync(ct)
            : null;

        var values = new Dictionary<string, string?>
        {
            ["ad"] = contact.Name,
            ["siparis"] = order.PublicId,
            ["takip"] = tracking,
            ["durum"] = order.Status,
        };

        return await NotifyAsync(
            notificationEvent,
            new NotificationRecipient(contact.Email, contact.Phone, ContactId: contact.Id, Name: contact.Name),
            values, order.Id, "order", ct);
    }

    public async Task<int> NotifyUsersAsync(
        Guid companyId, IReadOnlyCollection<Guid> userIds, NotificationEvent notificationEvent,
        string body, string? subject = null, Guid? sourceId = null, string? sourceType = null,
        CancellationToken ct = default)
    {
        if (companyId == Guid.Empty || userIds.Count == 0 || string.IsNullOrWhiteSpace(body))
            return 0;

        // Tercih sorgusu şirkete göre daraltılıyor: arka plan işlerinde kiracı süzgeci kapalı
        // olduğu için filtresiz bir okuma başka bir şirketin tercihini uygulayabilirdi.
        var preference = await db.NotificationPreferences.AsNoTracking()
            .FirstOrDefaultAsync(p => p.CompanyId == companyId && p.Event == notificationEvent, ct);

        if (!IsChannelEnabled(preference, notificationEvent, NotificationChannel.InApp))
            return 0;

        // Aynı kullanıcıya iki kez yazmamak için: çağıran listeyi rollerden birleştirebilir ve
        // bir kişi birden fazla rolde olabilir.
        foreach (var userId in userIds.Distinct())
        {
            var notification = Notification.Create(
                notificationEvent, NotificationChannel.InApp, userId.ToString(), body, subject,
                userId: userId, sourceId: sourceId, sourceType: sourceType);

            notification.CompanyId = companyId;

            // Uygulama içi bildirimde "gönderim" satırın yazılmasıdır; dış sağlayıcı yok.
            // Kuyrukta bırakılırsa yeniden deneme işi onu boşuna toplamaya çalışırdı.
            notification.MarkSent(dateTime.Now);

            db.Notifications.Add(notification);
        }

        await db.SaveChangesAsync(ct);
        return userIds.Distinct().Count();
    }

    public async Task<NotificationResult> RetryPendingAsync(int limit = 50, CancellationToken ct = default)
    {
        var pending = await db.Notifications
            .Where(n => n.Status == NotificationStatus.Pending && n.Attempts > 0
                        && n.Attempts < Notification.MaxAttempts)
            .OrderBy(n => n.Created)
            .Take(Math.Clamp(limit, 1, 200))
            .ToListAsync(ct);

        int sent = 0, failed = 0;

        foreach (var notification in pending)
        {
            if (await DispatchAsync(notification, ct)) sent++;
            else failed++;
        }

        await db.SaveChangesAsync(ct);

        if (pending.Count > 0)
            logger.LogInformation("Bekleyen bildirim denemesi: {Sent} gönderildi, {Failed} başarısız", sent, failed);

        return new NotificationResult(sent, 0, failed, []);
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    /// <summary>Bildirimi kanalına gönderir ve sonucu kaydın üzerine işler.</summary>
    private async Task<bool> DispatchAsync(Notification notification, CancellationToken ct)
    {
        try
        {
            switch (notification.Channel)
            {
                case NotificationChannel.Email:
                    await email.SendAsync(
                        notification.Recipient, notification.Subject ?? "Rota bildirimi",
                        $"<p>{System.Net.WebUtility.HtmlEncode(notification.Body).Replace("\n", "<br />")}</p>", ct);

                    notification.MarkSent(dateTime.Now);
                    return true;

                case NotificationChannel.Sms:
                    if (!sms.IsConfigured)
                    {
                        notification.MarkSkipped("SMS sağlayıcısı yapılandırılmamış.");
                        return false;
                    }

                    var result = await sms.SendAsync(notification.Recipient, notification.Body, ct);
                    if (result.Success) { notification.MarkSent(dateTime.Now, result.MessageId); return true; }

                    notification.MarkFailed(result.Error ?? "SMS gönderilemedi.", result.IsPermanent);
                    return false;

                default:
                    // Uygulama içi ve push bildiriminde ayrı bir taşıyıcı yok: kayıt oluşması
                    // yeterli, panel çan simgesi bu tablodan okur.
                    notification.MarkSent(dateTime.Now);
                    return true;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Bildirim gönderilemedi ({Channel})", notification.Channel);
            notification.MarkFailed(ex.Message);
            return false;
        }
    }

    private static bool IsChannelEnabled(
        NotificationPreference? preference, NotificationEvent notificationEvent, NotificationChannel channel)
    {
        if (preference is not null) return preference.IsEnabled(channel);

        var (emailOn, smsOn, pushOn, inAppOn) = NotificationPreference.Defaults(notificationEvent);
        return channel switch
        {
            NotificationChannel.Email => emailOn,
            NotificationChannel.Sms => smsOn,
            NotificationChannel.Push => pushOn,
            _ => inAppOn,
        };
    }

    private static string? AddressFor(NotificationChannel channel, NotificationRecipient recipient) =>
        channel switch
        {
            NotificationChannel.Email => string.IsNullOrWhiteSpace(recipient.Email) ? null : recipient.Email,
            NotificationChannel.Sms => ISmsService.NormalizePhone(recipient.Phone),
            _ => recipient.UserId?.ToString() ?? recipient.ContactId?.ToString(),
        };

    private static (string? Subject, string Body) Render(
        NotificationTemplate? template, NotificationEvent notificationEvent,
        NotificationChannel channel, IReadOnlyDictionary<string, string?> values)
    {
        if (template is not null)
            return (NotificationTemplate.Render(template.Subject ?? "", values),
                    NotificationTemplate.Render(template.Body, values));

        var (subject, body) = DefaultTemplates.For(notificationEvent, channel);
        return (NotificationTemplate.Render(subject, values), NotificationTemplate.Render(body, values));
    }

    private async Task<Guid> ResolveCompanyIdAsync(NotificationRecipient recipient, CancellationToken ct)
    {
        if (recipient.ContactId is { } contactId)
            return await db.Contacts.AsNoTracking()
                .Where(c => c.Id == contactId).Select(c => c.CompanyId).FirstOrDefaultAsync(ct);

        // Kiracı interceptor'ı HTTP bağlamında zaten dolduruyor; buraya yalnızca arka plan
        // işlerinde düşülür ve o durumda kayıt kiracısız kalmamalı.
        return await db.Companies.AsNoTracking().Select(c => c.Id).FirstOrDefaultAsync(ct);
    }
}

/// <summary>
/// Yerleşik şablonlar. Operasyon ekibi kendi metnini tanımlayana kadar bunlar kullanılır.
///
/// <para>SMS metinleri kasıtlı olarak kısa: tek SMS 160 karakter (Türkçe karakter varsa 70),
/// aşan her mesaj ayrı ücretlendirilir.</para>
/// </summary>
internal static class DefaultTemplates
{
    public static (string Subject, string Body) For(NotificationEvent e, NotificationChannel channel) =>
        channel == NotificationChannel.Sms ? Sms(e) : Long(e);

    private static (string, string) Sms(NotificationEvent e) => e switch
    {
        NotificationEvent.OrderCreated => ("Sipariş alındı", "Siparişiniz alındı. Takip: {takip}"),
        NotificationEvent.OrderDispatched => ("Yola çıktı", "Siparişiniz yola çıktı. Takip: {takip}"),
        NotificationEvent.OrderStarted => ("Dağıtımda", "Siparişiniz bugün teslim edilecek. Takip: {takip}"),
        NotificationEvent.OrderCompleted => ("Teslim edildi", "Siparişiniz teslim edildi. Teşekkürler."),
        NotificationEvent.OrderCancelled => ("İptal", "Siparişiniz iptal edildi. Takip: {takip}"),
        NotificationEvent.DeliveryReminder => ("Hatırlatma", "Teslimatınız yarın. Takip: {takip}"),
        NotificationEvent.DelayNotice => ("Gecikme", "Teslimatınızda gecikme oluştu. Takip: {takip}"),
        NotificationEvent.DriverAssigned => ("Yeni görev", "Size yeni bir görev atandı: {siparis}"),
        NotificationEvent.InvoiceIssued => ("Fatura", "Faturanız düzenlendi: {siparis}"),
        NotificationEvent.InvoiceOverdue => ("Vade", "Faturanızın vadesi geçti: {siparis}"),
        _ => ("Bildirim", "{siparis} hakkında bir güncelleme var."),
    };

    private static (string, string) Long(NotificationEvent e) => e switch
    {
        NotificationEvent.OrderCreated =>
            ("Siparişiniz alındı", "Sayın {ad},\n\n{siparis} numaralı siparişiniz alındı.\nTakip numarası: {takip}"),

        NotificationEvent.OrderDispatched =>
            ("Siparişiniz yola çıktı", "Sayın {ad},\n\n{siparis} numaralı siparişiniz yola çıktı.\nTakip numarası: {takip}"),

        NotificationEvent.OrderStarted =>
            ("Siparişiniz dağıtımda", "Sayın {ad},\n\n{siparis} numaralı siparişiniz bugün teslim edilecek.\nTakip: {takip}"),

        NotificationEvent.OrderCompleted =>
            ("Siparişiniz teslim edildi", "Sayın {ad},\n\n{siparis} numaralı siparişiniz teslim edildi. Teşekkür ederiz."),

        NotificationEvent.OrderCancelled =>
            ("Siparişiniz iptal edildi", "Sayın {ad},\n\n{siparis} numaralı siparişiniz iptal edildi."),

        NotificationEvent.DeliveryReminder =>
            ("Teslimat hatırlatması", "Sayın {ad},\n\n{siparis} numaralı siparişiniz yarın teslim edilecek.\nTakip: {takip}"),

        NotificationEvent.DelayNotice =>
            ("Teslimatta gecikme", "Sayın {ad},\n\n{siparis} numaralı teslimatınızda gecikme oluştu. En kısa sürede bilgilendirileceksiniz."),

        NotificationEvent.DriverAssigned =>
            ("Yeni görev", "{siparis} numaralı sipariş size atandı."),

        NotificationEvent.InvoiceIssued =>
            ("Faturanız düzenlendi", "Sayın {ad},\n\n{siparis} numaralı siparişinizin faturası düzenlendi."),

        NotificationEvent.InvoiceOverdue =>
            ("Fatura vadesi geçti", "Sayın {ad},\n\n{siparis} numaralı faturanızın vadesi geçmiştir."),

        _ => ("Bildirim", "{siparis} hakkında bir güncelleme var."),
    };
}
