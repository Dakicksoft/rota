using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Bir bildirim isteğinin sonucu — kanal başına ne olduğu.</summary>
public sealed record NotificationResult(int Sent, int Skipped, int Failed, IReadOnlyList<string> Notes);

/// <summary>Bildirim alıcısı. En az bir iletişim kanalı dolu olmalı.</summary>
public sealed record NotificationRecipient(
    string? Email = null, string? Phone = null, Guid? UserId = null, Guid? ContactId = null,
    string? Name = null);

/// <summary>
/// Olay bazlı bildirim gönderimi.
///
/// <para>Akış: olay → tercih süzgeci (hangi kanallar açık) → şablon → yer tutucu doldurma →
/// kanal servisi → kayıt. Her adım kayda geçer çünkü "müşteriye haber verdik mi" sorusu
/// operasyonda sürekli sorulur.</para>
/// </summary>
public interface INotificationService
{
    /// <summary>
    /// Olayı tetikler: tercihlerde açık olan her kanal için şablonu doldurup gönderir.
    /// Eksik iletişim bilgisi olan kanallar <b>atlanır</b>, hata sayılmaz.
    /// </summary>
    Task<NotificationResult> NotifyAsync(
        NotificationEvent notificationEvent, NotificationRecipient recipient,
        IReadOnlyDictionary<string, string?> values,
        Guid? sourceId = null, string? sourceType = null, CancellationToken ct = default);

    /// <summary>Bir siparişin olayını ilgili müşteriye bildirir; alıcıyı kendi çözer.</summary>
    Task<NotificationResult> NotifyOrderAsync(
        Guid orderId, NotificationEvent notificationEvent, CancellationToken ct = default);

    /// <summary>
    /// Panel kullanıcılarına <b>uygulama içi</b> bildirim yazar — çandaki rozetin kaynağı budur.
    ///
    /// <para><see cref="NotifyAsync"/>'den ayrı durmasının sebebi alıcının farklı olması: o,
    /// müşteriye ulaşmayı dener (e-posta/SMS) ve iletişim bilgisi ister. Burada alıcı zaten
    /// sistemde oturum açan biri; adres yok, kayıt doğrudan kullanıcının kimliğine yazılır ve
    /// panel bir dahaki bakışında görür. Ücretli kanal kullanılmaz.</para>
    ///
    /// <para><paramref name="companyId"/> <b>açıkça</b> istenir: bu yol çoğunlukla arka plan
    /// işlerinden çağrılır ve orada oturum bağlamı yoktur — kiracıyı tahmin etmek bildirimi
    /// yanlış şirkete yazardı.</para>
    /// </summary>
    /// <returns>Yazılan bildirim sayısı.</returns>
    Task<int> NotifyUsersAsync(
        Guid companyId, IReadOnlyCollection<Guid> userIds, NotificationEvent notificationEvent,
        string body, string? subject = null, Guid? sourceId = null, string? sourceType = null,
        CancellationToken ct = default);

    /// <summary>Başarısız ve deneme hakkı kalan bildirimleri yeniden gönderir.</summary>
    Task<NotificationResult> RetryPendingAsync(int limit = 50, CancellationToken ct = default);
}
