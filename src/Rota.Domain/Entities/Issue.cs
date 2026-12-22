using NetTopologySuite.Geometries;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Arıza/sorun kaydı (Fleetbase <c>Issue</c>) — araç/sürücü sorunu: kategori, tip, öncelik, durum,
/// konum, zaman çizelgesi. Şirkete bağlıdır.
/// </summary>
public sealed class Issue : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid? DriverId { get; private set; }
    public Guid? VehicleId { get; private set; }
    public Guid? OrderId { get; private set; }
    public Guid? AssignedToUserId { get; private set; }
    public Guid? ReportedByUserId { get; private set; }

    public string Title { get; private set; } = null!;
    public string? Category { get; private set; }
    public string? Type { get; private set; }
    public string? Report { get; private set; }
    public string Priority { get; private set; } = "medium";   // low | medium | high | critical
    public string Status { get; private set; } = "pending";    // pending | in-progress | resolved | reopened
    public Point? Location { get; private set; }
    public DateTime? ResolvedAt { get; private set; }

    private Issue() { }

    public static Issue Create(
        string title, string? category = null, string? type = null, string priority = "medium", string? report = null,
        Guid? vehicleId = null, Guid? driverId = null, Guid? orderId = null,
        double? longitude = null, double? latitude = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return new Issue
        {
            PublicId = PublicIdGenerator.New("issue"),
            Title = title.Trim(),
            Category = category?.Trim(),
            Type = type?.Trim(),
            Priority = string.IsNullOrWhiteSpace(priority) ? "medium" : priority.Trim().ToLowerInvariant(),
            Report = report?.Trim(),
            VehicleId = vehicleId,
            DriverId = driverId,
            OrderId = orderId,
            Location = longitude.HasValue && latitude.HasValue ? GeoFactory.Point(longitude.Value, latitude.Value) : null,
            Status = "pending",
        };
    }

    public void SetStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        Status = status.Trim().ToLowerInvariant();
    }

    public void Resolve(DateTime at)
    {
        Status = "resolved";
        ResolvedAt = at;
    }

    /// <summary>
    /// Bildirim içeriğini düzeltir.
    ///
    /// <para>Durum ve çözüm zamanı burada değişmiyor: ikisini de iş akışı yazıyor
    /// (<see cref="SetStatus"/>, <see cref="Resolve"/>). Aynı forma konsaydı başlığı
    /// düzelten kullanıcı kapanmış bir arızayı yeniden açabilirdi. Konum da dışarıda —
    /// arızanın bildirildiği yer, sonradan yazılan bir bilgi değil.</para>
    /// </summary>
    public void Update(
        string title, string? category, string? type, string priority, string? report,
        Guid? vehicleId, Guid? driverId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        Title = title.Trim();
        Category = category?.Trim();
        Type = type?.Trim();
        Priority = string.IsNullOrWhiteSpace(priority) ? Priority : priority.Trim().ToLowerInvariant();
        Report = report?.Trim();
        VehicleId = vehicleId;
        DriverId = driverId;
    }
}
