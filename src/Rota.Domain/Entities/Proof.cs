using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Teslim kanıtı (Fleetbase <c>Proof</c>) — imza / QR-okuma / fotoğraf. Polimorfik özne
/// (Order/Waypoint/Parcel), opsiyonel dosya (<see cref="FileId"/> → StoredFile). Şirkete bağlıdır.
/// </summary>
public sealed class Proof : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid OrderId { get; private set; }
    public Guid SubjectId { get; private set; }
    public string SubjectType { get; private set; } = null!;   // "order" | "waypoint" | "parcel"
    public Guid? FileId { get; private set; }
    public string? Remarks { get; private set; }
    public string? RawData { get; private set; }
    public string? Data { get; private set; }                  // jsonb

    private Proof() { }

    public static Proof Create(
        Guid orderId, Guid subjectId, string subjectType, Guid? fileId = null,
        string? remarks = null, string? rawData = null, string? data = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectType);
        return new Proof
        {
            PublicId = PublicIdGenerator.New("proof"),
            OrderId = orderId,
            SubjectId = subjectId,
            SubjectType = subjectType.Trim().ToLowerInvariant(),
            FileId = fileId,
            Remarks = remarks?.Trim(),
            RawData = rawData,
            Data = data,
        };
    }
}
