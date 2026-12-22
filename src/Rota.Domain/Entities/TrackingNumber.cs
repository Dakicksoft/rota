using System.Security.Cryptography;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Takip numarası (Fleetbase <c>TrackingNumber</c>) — insan-okur kod + polimorfik sahip
/// (Order/Parcel/Waypoint). Kendi <see cref="TrackingStatus"/> akışına (zaman çizelgesi) sahiptir.
/// Şirkete bağlıdır.
/// </summary>
public sealed class TrackingNumber : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public string Code { get; private set; } = null!;      // insan-okur takip kodu
    public Guid OwnerId { get; private set; }
    public string OwnerType { get; private set; } = null!;  // "order" | "parcel" | "waypoint"
    public string? Region { get; private set; }
    public string? QrCode { get; private set; }
    public string? Barcode { get; private set; }

    private TrackingNumber() { }

    public static TrackingNumber Create(Guid ownerId, string ownerType, string? region = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerType);
        var code = GenerateCode();
        return new TrackingNumber
        {
            Code = code,
            OwnerId = ownerId,
            OwnerType = ownerType.Trim().ToLowerInvariant(),
            Region = region?.Trim(),
            Barcode = code,
        };
    }

    /// <summary>İnsan-okur kod: <c>RT</c> + 12 hane (tahmin-edilemez).</summary>
    private static string GenerateCode()
    {
        Span<char> digits = stackalloc char[12];
        var bytes = RandomNumberGenerator.GetBytes(12);
        for (var i = 0; i < 12; i++)
            digits[i] = (char)('0' + (bytes[i] % 10));
        return $"RT{new string(digits)}";
    }
}
