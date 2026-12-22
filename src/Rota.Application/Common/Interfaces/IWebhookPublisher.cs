namespace Rota.Application.Common.Interfaces;

/// <summary>Bir olayın kaç uca kuyruklandığı ve kaçının hemen gittiği.</summary>
public sealed record WebhookPublishResult(int Queued, int Delivered, int Failed)
{
    public static WebhookPublishResult None { get; } = new(0, 0, 0);
}

/// <summary>
/// Olayları abone webhook uçlarına yayınlar.
///
/// <para>Gönderim <b>çağıranı bloklamaz gibi davranmaz</b>: kayıt hemen oluşturulur, ilk
/// deneme aynı istek içinde yapılır, başarısızsa kuyrukta kalır. Böylece hem müşteri
/// olayı anında alır hem de bizim işlemimiz dış sistemin yavaşlığına takılıp kalmaz
/// (istemcide kısa zaman aşımı var).</para>
/// </summary>
public interface IWebhookPublisher
{
    /// <summary>
    /// Olayı, o olaya abone tüm aktif uçlara yayınlar.
    /// </summary>
    /// <param name="companyId">
    /// Hedef kiracı. Arka plan işlerinde HTTP bağlamı olmadığı için açıkça verilir.
    /// </param>
    Task<WebhookPublishResult> PublishAsync(
        Guid companyId, string eventName, object payload, CancellationToken ct = default);

    /// <summary>Zamanı gelmiş başarısız gönderimleri yeniden dener.</summary>
    Task<WebhookPublishResult> RetryDueAsync(int limit = 100, CancellationToken ct = default);

    /// <summary>Ucun doğru kurulduğunu doğrulamak için deneme olayı gönderir.</summary>
    Task<WebhookPublishResult> PingAsync(Guid endpointId, CancellationToken ct = default);
}
