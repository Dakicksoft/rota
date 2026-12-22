using Rota.Domain.Common;
using Rota.Domain.Enums;

namespace Rota.Domain.Entities;

/// <summary>
/// Kullanıcının ürün hakkındaki geri bildirimi: öneri, istek veya hata bildirimi.
///
/// <para><see cref="Issue"/> ile karıştırılmamalı — o <b>operasyonel</b> bir sorunu (araç arızası,
/// sürücü sorunu) izler; bu ise <b>yazılım</b> hakkındadır ve müşteri operasyonunun bir parçası
/// değildir. Yine de şirkete bağlıdır: bir kiracının geri bildirimi başka kiracıya görünmez.</para>
/// </summary>
public sealed class Feedback : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public FeedbackType Type { get; private set; }
    public FeedbackStatus Status { get; private set; } = FeedbackStatus.New;

    public string Subject { get; private set; } = null!;
    public string Message { get; private set; } = null!;

    /// <summary>Bildirimin gönderildiği sayfa — hatayı yeniden üretmeyi kolaylaştırır.</summary>
    public string? PageUrl { get; private set; }

    /// <summary>Ekibin yanıtı; kullanıcıya gösterilir.</summary>
    public string? Response { get; private set; }

    public DateTime? ResolvedAt { get; private set; }

    private Feedback() { }

    public static Feedback Create(
        FeedbackType type, string subject, string message, string? pageUrl = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        return new Feedback
        {
            PublicId = PublicIdGenerator.New("fb"),
            Type = type,
            Subject = subject.Trim(),
            Message = message.Trim(),
            // Uzun kuyruklu adresler kesilir: sütun sınırı aşılmasın.
            PageUrl = pageUrl?.Length > 512 ? pageUrl[..512] : pageUrl?.Trim(),
        };
    }

    /// <summary>Durumu ilerletir. <c>Resolved</c> ise çözüm anı damgalanır.</summary>
    public void SetStatus(FeedbackStatus status, string? response = null, DateTime? utcNow = null)
    {
        Status = status;
        if (!string.IsNullOrWhiteSpace(response)) Response = response.Trim();

        ResolvedAt = status == FeedbackStatus.Resolved
            ? ResolvedAt ?? (utcNow ?? DateTime.UtcNow)   // ilk çözüm anı korunur
            : null;
    }
}
