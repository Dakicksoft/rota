using Rota.Domain.Common;
using Rota.Domain.Packing;

namespace Rota.Domain.Entities;

/// <summary>
/// Yük (Fleetbase <c>Payload</c>) — bir siparişin kargo kabı. Alım/teslim/iade adresleri (Place),
/// kapıda ödeme (COD, kuruş), ödeme yöntemi. Koliler <see cref="Parcel"/>, duraklar
/// <see cref="Waypoint"/> ile bağlanır. Şirkete bağlıdır.
/// </summary>
public sealed class Payload : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid? PickupId { get; private set; }
    public Guid? DropoffId { get; private set; }
    public Guid? ReturnId { get; private set; }
    public Guid? CurrentWaypointId { get; private set; }

    public string? Type { get; private set; }
    public long? CodAmount { get; private set; }        // kuruş (Money minor units)
    public string? CodCurrency { get; private set; }
    public string? CodPaymentMethod { get; private set; }
    public string? PaymentMethod { get; private set; }
    public string? Meta { get; private set; }

    // ── Ekipman ve soğuk zincir gereksinimi (Adım 7) ────────────────────────
    // Yükün ne istediği burada; aracın ne sunduğu Vehicle'da. Eşleştirmeyi
    // EquipmentCompatibility yapar.

    /// <summary>Yükün gerektirdiği ekipman — boşsa herhangi bir araçla taşınabilir.</summary>
    public EquipmentType? RequiredEquipment { get; private set; }

    /// <summary>Soğuk zincir rejimi. <c>Ambient</c> ise sıcaklık kontrolü aranmaz.</summary>
    public TemperatureRegime TemperatureRegime { get; private set; } = TemperatureRegime.Ambient;

    /// <summary>Rejimin varsayılan aralığı yerine elle daraltılmış alt sınır (°C).</summary>
    public decimal? MinTemperatureC { get; private set; }

    /// <summary>Rejimin varsayılan aralığı yerine elle daraltılmış üst sınır (°C).</summary>
    public decimal? MaxTemperatureC { get; private set; }

    private Payload() { }

    public static Payload Create(
        Guid? pickupId = null, Guid? dropoffId = null, Guid? returnId = null,
        string? type = null, long? codAmount = null, string? codCurrency = null,
        string? codPaymentMethod = null, string? paymentMethod = null)
    {
        return new Payload
        {
            PublicId = PublicIdGenerator.New("payload"),
            PickupId = pickupId,
            DropoffId = dropoffId,
            ReturnId = returnId,
            Type = type?.Trim(),
            CodAmount = codAmount,
            CodCurrency = codCurrency?.Trim().ToUpperInvariant(),
            CodPaymentMethod = codPaymentMethod?.Trim(),
            PaymentMethod = paymentMethod?.Trim(),
        };
    }

    public void SetCurrentWaypoint(Guid? waypointId) => CurrentWaypointId = waypointId;

    /// <summary>
    /// Ekipman ve sıcaklık gereksinimini belirler. Rejim <c>Ambient</c> ise sıcaklık
    /// aralığı temizlenir — kontrolsüz yükte aralık tutmak yanlış eşleştirme üretir.
    /// </summary>
    public void SetRequirements(
        EquipmentType? requiredEquipment, TemperatureRegime regime = TemperatureRegime.Ambient,
        decimal? minTemperatureC = null, decimal? maxTemperatureC = null)
    {
        RequiredEquipment = requiredEquipment;
        TemperatureRegime = regime;

        if (regime == TemperatureRegime.Ambient)
        {
            MinTemperatureC = null;
            MaxTemperatureC = null;
            return;
        }

        if (minTemperatureC is { } min && maxTemperatureC is { } max && min > max)
            throw new ArgumentException("En düşük sıcaklık en yüksekten büyük olamaz.", nameof(minTemperatureC));

        MinTemperatureC = minTemperatureC;
        MaxTemperatureC = maxTemperatureC;
    }

    /// <summary>
    /// Yükün korunması gereken sıcaklık aralığı: elle girilmişse o, yoksa rejimin
    /// varsayılanı.
    /// </summary>
    public (decimal Min, decimal Max) EffectiveTemperatureRange()
    {
        var (defaultMin, defaultMax) = EquipmentCompatibility.RangeFor(TemperatureRegime);
        return (MinTemperatureC ?? defaultMin, MaxTemperatureC ?? defaultMax);
    }

    /// <summary>Soğuk zincir gerektiriyor mu?</summary>
    public bool RequiresTemperatureControl => TemperatureRegime != TemperatureRegime.Ambient;
}
