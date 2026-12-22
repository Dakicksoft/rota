using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Sefer durağı (Fleetbase <c>ManifestStop</c>) — bir <see cref="Manifest"/>'in sıralı durağı.
/// Sipariş/adres/waypoint referansı, tahmini/gerçek varış, önceki duraktan mesafe/süre. Şirkete bağlıdır.
///
/// <para><see cref="StopType"/> durağın işini söyler: <c>pickup</c> yükün araca alındığı,
/// <c>dropoff</c> teslim edildiği yerdir. Alım durağı birden çok siparişe hizmet edebilir
/// (tek depo, çok teslimat) — bu yüzden alım durağında <see cref="OrderId"/> boş kalır.</para>
/// </summary>
public sealed class ManifestStop : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid ManifestId { get; private set; }
    public Guid? OrderId { get; private set; }
    public Guid? PlaceId { get; private set; }
    public Guid? WaypointId { get; private set; }

    public string Status { get; private set; } = "pending";  // pending | arrived | completed | skipped

    public string StopType { get; private set; } = "dropoff";  // pickup | dropoff

    public int Sequence { get; private set; }
    public DateTime? EstimatedArrival { get; private set; }
    public DateTime? ActualArrival { get; private set; }
    public double? DistanceFromPrevMeters { get; private set; }
    public double? DurationFromPrevSeconds { get; private set; }

    private ManifestStop() { }

    public static ManifestStop Create(
        Guid manifestId, int sequence, Guid? orderId = null, Guid? placeId = null, Guid? waypointId = null,
        DateTime? estimatedArrival = null, double? distanceFromPrevMeters = null, double? durationFromPrevSeconds = null,
        string stopType = "dropoff") =>
        new()
        {
            ManifestId = manifestId,
            Sequence = sequence,
            OrderId = orderId,
            PlaceId = placeId,
            WaypointId = waypointId,
            EstimatedArrival = estimatedArrival,
            DistanceFromPrevMeters = distanceFromPrevMeters,
            DurationFromPrevSeconds = durationFromPrevSeconds,
            Status = "pending",
            StopType = stopType,
        };

    // Durak geçişleri korumalı: tamamlanmış/atlanmış bir durağı yeniden işaretlemek sahadan
    // gelen mükerrer isteklerde geçmişi bozar. arrived yalnız bekleyen duraktan; completed ve
    // skipped bekleyen ya da varılmış duraktan geçilir.

    public void MarkArrived(DateTime at)
    {
        if (Status != "pending")
            throw new InvalidOperationException("Yalnız bekleyen durağa varış işlenebilir.");

        Status = "arrived";
        ActualArrival = at;
    }

    public void MarkCompleted()
    {
        if (Status is not ("pending" or "arrived"))
            throw new InvalidOperationException("Tamamlanmış ya da atlanmış durak yeniden işaretlenemez.");

        Status = "completed";
    }

    public void MarkSkipped()
    {
        if (Status is not ("pending" or "arrived"))
            throw new InvalidOperationException("Tamamlanmış ya da atlanmış durak yeniden işaretlenemez.");

        Status = "skipped";
    }

    /// <summary>Elle yeniden sıralamada yeni sıra numarasını yazar (1'den başlar).</summary>
    public void Resequence(int sequence)
    {
        if (sequence < 1)
            throw new ArgumentOutOfRangeException(nameof(sequence), "Sıra 1'den küçük olamaz.");

        Sequence = sequence;
    }

    /// <summary>Önceki duraktan mesafe/süreyi günceller — sıra değişince bacaklar yeniden hesaplanır.</summary>
    public void SetLeg(double? distanceMeters, double? durationSeconds)
    {
        DistanceFromPrevMeters = distanceMeters;
        DurationFromPrevSeconds = durationSeconds;
    }
}
