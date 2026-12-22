using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Bakım kaydı (Fleetbase <c>Maintenance</c> — basitleştirilmiş). Araç bakımı: tip, maliyet (işçilik +
/// parça, kuruş), durum, zamanlama. Tam WorkOrder/Equipment/Part/Warranty/Schedule alt-domaini ertelendi.
/// Şirkete bağlıdır.
/// </summary>
public sealed class Maintenance : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid? VehicleId { get; private set; }
    public string Title { get; private set; } = null!;
    public string? Type { get; private set; }             // preventive | corrective
    public string? Description { get; private set; }
    public long? LaborCost { get; private set; }          // kuruş
    public long? PartsCost { get; private set; }
    public long? TotalCost { get; private set; }
    public string Currency { get; private set; } = "TRY";
    public string Status { get; private set; } = "open";  // open | in-progress | completed
    public DateTime? ScheduledAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public double? Odometer { get; private set; }

    private Maintenance() { }

    public static Maintenance Create(
        Guid? vehicleId, string title, string? type = null, string? description = null,
        long? laborCost = null, long? partsCost = null, string currency = "TRY",
        DateTime? scheduledAt = null, double? odometer = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return new Maintenance
        {
            PublicId = PublicIdGenerator.New("maint"),
            VehicleId = vehicleId,
            Title = title.Trim(),
            Type = type?.Trim(),
            Description = description?.Trim(),
            LaborCost = laborCost,
            PartsCost = partsCost,
            TotalCost = (laborCost ?? 0) + (partsCost ?? 0) is var t && t > 0 ? t : null,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            ScheduledAt = scheduledAt,
            Odometer = odometer,
            Status = "open",
        };
    }

    public void SetStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        Status = status.Trim().ToLowerInvariant();
    }

    public void Complete(DateTime at)
    {
        Status = "completed";
        CompletedAt = at;
    }

    /// <summary>
    /// Bakım kaydını düzeltir.
    ///
    /// <para>Toplam maliyet burada yeniden hesaplanıyor — dışarıdan alınsaydı işçilik ve
    /// parça düzeltildiğinde toplam eski değerde kalır, filo gideri raporu sessizce yanlış
    /// olurdu.</para>
    ///
    /// <para>Durum ve tamamlanma zamanı dışarıda: ikisini de iş akışı yazıyor
    /// (<see cref="SetStatus"/>, <see cref="Complete"/>). Aynı forma konsaydı maliyeti
    /// düzelten kullanıcı kapanmış bir bakımı yeniden açabilirdi.</para>
    /// </summary>
    public void Update(
        Guid? vehicleId, string title, string? type, string? description,
        long? laborCost, long? partsCost, DateTime? scheduledAt, double? odometer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        VehicleId = vehicleId;
        Title = title.Trim();
        Type = type?.Trim();
        Description = description?.Trim();
        LaborCost = laborCost;
        PartsCost = partsCost;

        var total = (laborCost ?? 0) + (partsCost ?? 0);
        TotalCost = total > 0 ? total : null;

        ScheduledAt = scheduledAt;
        Odometer = odometer;
    }
}
