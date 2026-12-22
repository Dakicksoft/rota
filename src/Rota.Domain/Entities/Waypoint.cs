using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Durak (Fleetbase <c>Waypoint</c>) — bir <see cref="Payload"/>'ın sıralı durağı. Adres (Place),
/// sıra (<see cref="Sequence"/>), zaman penceresi, servis süresi ve durak-başı POD gereksinimi.
/// Şirkete bağlıdır.
/// </summary>
public sealed class Waypoint : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid PayloadId { get; private set; }
    public Guid PlaceId { get; private set; }
    public Guid? TrackingNumberId { get; private set; }

    public string? Type { get; private set; }       // pickup | dropoff | stop
    public int Sequence { get; private set; }
    public DateTime? TimeWindowStart { get; private set; }
    public DateTime? TimeWindowEnd { get; private set; }
    public int? ServiceTime { get; private set; }    // saniye
    public bool PodRequired { get; private set; }
    public string? PodMethod { get; private set; }
    public string? Notes { get; private set; }
    public string Status { get; private set; } = "pending";

    // ── Gerçekleşen zamanlar ────────────────────────────────────────────────
    // Bekleme ücreti planlanan değil fiili süreden hesaplanır; ayrıca gecikmenin kanıtı
    // bu iki damgadır.

    /// <summary>Aracın durağa fiilen vardığı an.</summary>
    public DateTime? ArrivedAt { get; private set; }

    /// <summary>Aracın duraktan fiilen ayrıldığı an.</summary>
    public DateTime? DepartedAt { get; private set; }

    // ── Randevu (Adım 4) ────────────────────────────────────────────────────
    // Zaman penceresi (TimeWindowStart/End) planlama kısıtıdır — rota optimizasyonu onu
    // kullanır. Randevu ise müşteriyle mutabık kalınmış, kaçırıldığında ceza doğuran
    // taahhüttür; bu yüzden tipi ve toleransı ayrıca tutulur.

    public AppointmentType AppointmentType { get; private set; } = AppointmentType.None;

    /// <summary>Kabul edilen sapma (dakika). Bu sürenin içindeki varış gecikme sayılmaz.</summary>
    public int FlexMinutes { get; private set; }

    /// <summary>Rampa/kapı numarası — büyük depolarda araç buraya yanaşır.</summary>
    public string? DockCode { get; private set; }

    /// <summary>Karşı tarafın verdiği randevu kodu; girişte bu numara sorulur.</summary>
    public string? AppointmentReference { get; private set; }

    private Waypoint() { }

    public static Waypoint Create(
        Guid payloadId, Guid placeId, int sequence, string? type = null,
        DateTime? timeWindowStart = null, DateTime? timeWindowEnd = null, int? serviceTime = null,
        bool podRequired = false, string? podMethod = null, string? notes = null)
    {
        return new Waypoint
        {
            PublicId = PublicIdGenerator.New("waypoint"),
            PayloadId = payloadId,
            PlaceId = placeId,
            Sequence = sequence,
            Type = type?.Trim().ToLowerInvariant(),
            TimeWindowStart = timeWindowStart,
            TimeWindowEnd = timeWindowEnd,
            ServiceTime = serviceTime,
            PodRequired = podRequired,
            PodMethod = podMethod?.Trim(),
            Notes = notes?.Trim(),
            Status = "pending",
        };
    }

    public void SetTrackingNumber(Guid trackingNumberId) => TrackingNumberId = trackingNumberId;

    public void SetStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        Status = status.Trim().ToLowerInvariant();
    }

    /// <summary>Varışı damgalar. Tekrar çağrılırsa ilk varış korunur — sürücü uygulaması
    /// aynı olayı iki kez gönderebilir ve bekleme süresi geriye kaymamalı.</summary>
    public void MarkArrived(DateTime at)
    {
        ArrivedAt ??= at;
        if (Status == "pending") Status = "arrived";
    }

    /// <summary>Ayrılışı damgalar. Varış kaydedilmemişse ayrılış anı varış sayılır
    /// (sürücü varış bildirimini atlamış olabilir) — böylece bekleme sıfır kalır, negatif olmaz.</summary>
    public void MarkDeparted(DateTime at)
    {
        ArrivedAt ??= at;
        DepartedAt = at;
        Status = "completed";
    }

    /// <summary>
    /// Durakta geçen fiili süre. Varış yoksa null; ayrılış yoksa <paramref name="now"/> ile
    /// ölçülür (araç hâlâ bekliyor demektir).
    /// </summary>
    public TimeSpan? DwellTime(DateTime? now = null)
    {
        if (ArrivedAt is not { } arrived) return null;

        var end = DepartedAt ?? now;
        if (end is not { } finish || finish < arrived) return TimeSpan.Zero;

        return finish - arrived;
    }

    /// <summary>Randevu bilgisini belirler.</summary>
    public void SetAppointment(
        AppointmentType type, DateTime? from, DateTime? to, int flexMinutes = 0,
        string? dockCode = null, string? reference = null)
    {
        AppointmentType = type;
        TimeWindowStart = from;
        TimeWindowEnd = to;
        FlexMinutes = Math.Max(0, flexMinutes);
        DockCode = dockCode?.Trim();
        AppointmentReference = reference?.Trim();
    }

    /// <summary>
    /// Randevunun bağlayıcı son anı — bu andan sonraki varış gecikmedir.
    ///
    /// <para>Aralık randevusunda pencerenin sonu, kesin saatte o saat esas alınır; ikisinde de
    /// tolerans eklenir. Randevu yoksa ya da sıra bekleniyorsa gecikme kavramı işlemez.</para>
    /// </summary>
    public DateTime? AppointmentDeadline() => AppointmentType switch
    {
        AppointmentType.Window => TimeWindowEnd?.AddMinutes(FlexMinutes),
        AppointmentType.Exact => (TimeWindowStart ?? TimeWindowEnd)?.AddMinutes(FlexMinutes),
        _ => null,
    };

    /// <summary>
    /// Randevuya göre gecikme (dakika). Randevu yoksa, varış kaydedilmemişse ya da
    /// zamanında varılmışsa <c>null</c>.
    /// </summary>
    public int? LateMinutes()
    {
        if (ArrivedAt is not { } arrived) return null;
        if (AppointmentDeadline() is not { } deadline) return null;

        var minutes = (int)Math.Ceiling((arrived - deadline).TotalMinutes);
        return minutes > 0 ? minutes : null;
    }

    /// <summary>Randevuya erken gelinip gelinmediği — bazı rampalar erken aracı da kabul etmez.</summary>
    public bool IsEarly() =>
        ArrivedAt is { } arrived
        && AppointmentType is AppointmentType.Window or AppointmentType.Exact
        && TimeWindowStart is { } start
        && arrived < start.AddMinutes(-FlexMinutes);
}
