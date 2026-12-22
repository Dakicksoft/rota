using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Mesajı kimin yazdığı.</summary>
public enum ChatAuthor
{
    /// <summary>Operasyon masası (panel kullanıcısı).</summary>
    Operations = 0,

    /// <summary>Sürücü.</summary>
    Driver = 1,

    /// <summary>Sistem — atama, gecikme, istisna gibi olaylar konuşmaya düşer.</summary>
    System = 2,
}

/// <summary>
/// Sürücüyle operasyon arasındaki konuşma.
///
/// <para><b>Neden telefon yerine:</b> "sana saat üçte söylemiştim" tartışmasının kaydı yok.
/// Yazışma sipariş ya da sefer bağlamına bağlanınca teslimat sonrası inceleme yapılabilir
/// hâle gelir.</para>
///
/// <para>Sürücü başına tek konuşma açılır; sipariş bağlamı mesajda taşınır. Her sipariş
/// için ayrı konuşma açmak sürücünün ekranını onlarca sohbetle doldurur.</para>
/// </summary>
public sealed class Conversation : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid DriverId { get; private set; }

    /// <summary>Konuşmanın açıldığı sipariş — sonradan başka siparişler de konuşulabilir.</summary>
    public Guid? OrderId { get; private set; }

    public string? Subject { get; private set; }

    public DateTime? LastMessageAt { get; private set; }
    public string? LastMessagePreview { get; private set; }

    /// <summary>Operasyonun okumadığı mesaj sayısı — panelde rozet.</summary>
    public int UnreadByOperations { get; private set; }

    /// <summary>Sürücünün okumadığı mesaj sayısı — mobilde rozet.</summary>
    public int UnreadByDriver { get; private set; }

    public bool IsClosed { get; private set; }

    private Conversation() { }

    public static Conversation Create(Guid driverId, Guid? orderId = null, string? subject = null) =>
        new()
        {
            PublicId = PublicIdGenerator.New("conv"),
            DriverId = driverId,
            OrderId = orderId,
            Subject = subject?.Trim(),
        };

    /// <summary>
    /// Yeni mesajla birlikte özet ve okunmamış sayaçlarını günceller. Yazan tarafın
    /// sayacı artmaz — kendi mesajını okumamış saymanın anlamı yok.
    /// </summary>
    public void RegisterMessage(ChatAuthor author, string body, DateTime at)
    {
        LastMessageAt = at;
        LastMessagePreview = Preview(body);

        switch (author)
        {
            case ChatAuthor.Driver:
                UnreadByOperations++;
                break;
            case ChatAuthor.Operations:
                UnreadByDriver++;
                break;
            default:
                // Sistem mesajı iki tarafa da bildirilir.
                UnreadByOperations++;
                UnreadByDriver++;
                break;
        }

        // Kapalı konuşmaya mesaj gelirse yeniden açılır: sürücü yazdıysa cevap bekliyordur.
        IsClosed = false;
    }

    public void MarkReadBy(ChatAuthor reader)
    {
        if (reader == ChatAuthor.Driver) UnreadByDriver = 0;
        else if (reader == ChatAuthor.Operations) UnreadByOperations = 0;
    }

    public void Close() => IsClosed = true;

    public void Reopen() => IsClosed = false;

    /// <summary>Liste ekranında satıra sığacak kısa özet.</summary>
    private static string Preview(string body)
    {
        var trimmed = body.Trim().ReplaceLineEndings(" ");
        return trimmed.Length <= 120 ? trimmed : trimmed[..117] + "…";
    }
}

/// <summary>
/// Konuşmadaki tek mesaj. Silinmez, düzenlenmez: kaydın değeri değiştirilemez
/// olmasından gelir.
///
/// <para><c>ChatMessage</c> değil <c>ConversationMessage</c>: ilk ad
/// <c>Microsoft.Extensions.AI.ChatMessage</c> ile çakışıyor ve Copilot kodunda
/// belirsizlik üretiyordu.</para>
/// </summary>
public sealed class ConversationMessage : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid ConversationId { get; private set; }

    public ChatAuthor Author { get; private set; }

    /// <summary>Panel kullanıcısı yazdıysa kimliği; sürücü ve sistem mesajlarında null.</summary>
    public Guid? AuthorUserId { get; private set; }

    /// <summary>Mesajın ilgili olduğu sipariş — aynı konuşmada birden çok iş konuşulabilir.</summary>
    public Guid? OrderId { get; private set; }

    public string Body { get; private set; } = null!;

    /// <summary>Ek dosya (fotoğraf, evrak).</summary>
    public Guid? AttachmentFileId { get; private set; }

    /// <summary>Mesaj atıldığı andaki konum — sürücü mesajlarında bağlam sağlar.</summary>
    public double? Latitude { get; private set; }
    public double? Longitude { get; private set; }

    public DateTime SentAt { get; private set; }

    private ConversationMessage() { }

    public static ConversationMessage Create(
        Guid conversationId, ChatAuthor author, string body, DateTime sentAt,
        Guid? authorUserId = null, Guid? orderId = null, Guid? attachmentFileId = null,
        double? latitude = null, double? longitude = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

        return new ConversationMessage
        {
            ConversationId = conversationId,
            Author = author,
            AuthorUserId = authorUserId,
            OrderId = orderId,
            Body = body.Trim(),
            AttachmentFileId = attachmentFileId,
            Latitude = latitude,
            Longitude = longitude,
            SentAt = sentAt,
        };
    }

    public static string Label(ChatAuthor author) => author switch
    {
        ChatAuthor.Operations => "Operasyon",
        ChatAuthor.Driver => "Sürücü",
        _ => "Sistem",
    };
}
