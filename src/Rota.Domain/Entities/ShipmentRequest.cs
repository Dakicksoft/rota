using Rota.Domain.Common;

namespace Rota.Domain.Entities;

public enum ShipmentRequestStatus
{
    /// <summary>Müşteri gönderdi, taşıyıcı henüz bakmadı.</summary>
    Pending = 0,

    /// <summary>Taşıyıcı kabul etti ve siparişe dönüştürdü.</summary>
    Converted = 1,

    /// <summary>Taşıyıcı reddetti; gerekçe müşteriye gösteriliyor.</summary>
    Rejected = 2,

    /// <summary>Müşteri kendi vazgeçti.</summary>
    Canceled = 3,
}

/// <summary>
/// Kurumsal müşterinin portaldan gönderdiği taşıma talebi.
///
/// <para><b>Neden ayrı bir varlık, taslak sipariş değil:</b> müşteri operasyonel sipariş
/// tablosuna satır yazamamalı. Sipariş; yük, koli, durak ve tarife bağı isteyen bir kayıt
/// ve bunların hiçbirini müşteri veremez — adresini serbest metin yazar, taşıyıcı onu
/// kendi <see cref="Place"/> kayıtlarına bağlar. Talebi siparişe çeviren karar taşıyıcıya
/// ait; talep o karar verilene kadar operasyonun içinde görünmüyor.</para>
///
/// <para><b>Adresler serbest metin, bilerek:</b> müşteri taşıyıcının adres defterini
/// görmüyor ve görmemeli — orada başka müşterilerin alım/teslim noktaları var. Eşleştirme
/// onay sırasında operatör tarafından yapılıyor.</para>
/// </summary>
public sealed class ShipmentRequest : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public string PublicId { get; private set; } = null!;

    /// <summary>Talebi gönderen müşteri (Fleet-Ops <see cref="Contact"/>).</summary>
    public Guid CustomerId { get; private set; }

    public ShipmentRequestStatus Status { get; private set; } = ShipmentRequestStatus.Pending;

    // ── Müşterinin verdiği bilgiler ─────────────────────────────────────────

    public string PickupAddress { get; private set; } = null!;
    public string DropoffAddress { get; private set; } = null!;

    public string? PickupContact { get; private set; }
    public string? DropoffContact { get; private set; }

    /// <summary>Müşterinin istediği alım tarihi; taşıyıcı için bağlayıcı değil.</summary>
    public DateTime? RequestedPickupAt { get; private set; }

    /// <summary>Yükün ne olduğu — "20 palet beyaz eşya" gibi.</summary>
    public string CargoDescription { get; private set; } = null!;

    /// <summary>Toplam ağırlık (kg). Müşterinin beyanı; taşıyıcı doğruluyor.</summary>
    public double? WeightKg { get; private set; }

    /// <summary>Parça/koli adedi.</summary>
    public int? PieceCount { get; private set; }

    public string? Notes { get; private set; }

    // ── Taşıyıcının kararı ──────────────────────────────────────────────────

    public DateTime? ReviewedAt { get; private set; }

    /// <summary>Kararı veren konsol kullanıcısı.</summary>
    public Guid? ReviewedBy { get; private set; }

    /// <summary>Reddetme gerekçesi — müşteriye gösteriliyor, bu yüzden zorunlu.</summary>
    public string? RejectionReason { get; private set; }

    /// <summary>Talep siparişe dönüştüyse oluşan sipariş.</summary>
    public Guid? OrderId { get; private set; }

    private ShipmentRequest() { }

    public static ShipmentRequest Create(
        Guid customerId, string pickupAddress, string dropoffAddress, string cargoDescription,
        string? pickupContact = null, string? dropoffContact = null,
        DateTime? requestedPickupAt = null, double? weightKg = null, int? pieceCount = null,
        string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pickupAddress);
        ArgumentException.ThrowIfNullOrWhiteSpace(dropoffAddress);
        ArgumentException.ThrowIfNullOrWhiteSpace(cargoDescription);

        if (weightKg is <= 0)
            throw new ArgumentException("Ağırlık sıfırdan büyük olmalı.", nameof(weightKg));

        if (pieceCount is <= 0)
            throw new ArgumentException("Parça adedi sıfırdan büyük olmalı.", nameof(pieceCount));

        return new ShipmentRequest
        {
            PublicId = PublicIdGenerator.New("req"),
            CustomerId = customerId,
            PickupAddress = pickupAddress.Trim(),
            DropoffAddress = dropoffAddress.Trim(),
            CargoDescription = cargoDescription.Trim(),
            PickupContact = pickupContact?.Trim(),
            DropoffContact = dropoffContact?.Trim(),
            RequestedPickupAt = requestedPickupAt,
            WeightKg = weightKg,
            PieceCount = pieceCount,
            Notes = notes?.Trim(),
        };
    }

    /// <summary>
    /// Talebi siparişe bağlar. Yalnızca bekleyen talep dönüştürülebilir: reddedilmiş ya da
    /// zaten dönüştürülmüş bir talebi yeniden işlemek, aynı yükün iki kez taşınması demek.
    /// </summary>
    public void MarkConverted(Guid orderId, DateTime at, Guid? reviewedBy)
    {
        if (Status != ShipmentRequestStatus.Pending)
            throw new InvalidOperationException($"Yalnızca bekleyen talep siparişe dönüştürülebilir (şu an: {Status}).");

        Status = ShipmentRequestStatus.Converted;
        OrderId = orderId;
        ReviewedAt = at;
        ReviewedBy = reviewedBy;
    }

    /// <summary>
    /// Talebi reddeder. Gerekçe zorunlu — müşteri neden reddedildiğini bilmeden aynı
    /// talebi tekrar gönderir ve iki taraf da vakit kaybeder.
    /// </summary>
    public void Reject(string reason, DateTime at, Guid? reviewedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (Status != ShipmentRequestStatus.Pending)
            throw new InvalidOperationException($"Yalnızca bekleyen talep reddedilebilir (şu an: {Status}).");

        Status = ShipmentRequestStatus.Rejected;
        RejectionReason = reason.Trim();
        ReviewedAt = at;
        ReviewedBy = reviewedBy;
    }

    /// <summary>
    /// Müşteri kendi talebini geri çeker. Taşıyıcı bakmaya başladıysa (karar verildiyse)
    /// artık geri çekilemiyor.
    /// </summary>
    public void CancelByCustomer(DateTime at)
    {
        if (Status != ShipmentRequestStatus.Pending)
            throw new InvalidOperationException($"Yalnızca bekleyen talep iptal edilebilir (şu an: {Status}).");

        Status = ShipmentRequestStatus.Canceled;
        ReviewedAt = at;
    }
}
