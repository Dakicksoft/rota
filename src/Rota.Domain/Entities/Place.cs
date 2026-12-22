using NetTopologySuite.Geometries;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Adres bileşenleri (Create/Update ergonomisi için gruplanmış). TR: il/ilçe/mahalle.</summary>
public sealed record PlaceAddress(
    string? Street1 = null,
    string? Street2 = null,
    string? Neighborhood = null,  // mahalle
    string? District = null,      // ilçe
    string? City = null,          // şehir
    string? Province = null,      // il
    string? PostalCode = null,
    string? Building = null,
    string? Country = null,
    string? SecurityAccessCode = null);

/// <summary>
/// Adres/konum (Fleetbase <c>Place</c> karşılığı). Sipariş pickup/dropoff/return ve waypoint hedefi
/// olur. TR adres bileşenleri + spatial konum (<see cref="Point"/>, SRID 4326). Şirkete bağlıdır.
/// </summary>
public sealed class Place : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string? Street1 { get; private set; }
    public string? Street2 { get; private set; }
    public string? Neighborhood { get; private set; }
    public string? District { get; private set; }
    public string? City { get; private set; }
    public string? Province { get; private set; }
    public string? PostalCode { get; private set; }
    public string? Building { get; private set; }
    public string? Country { get; private set; }
    public string? SecurityAccessCode { get; private set; }
    public string? Phone { get; private set; }
    public string? Type { get; private set; }

    /// <summary>Konum (WGS84 / SRID 4326). Henüz geocode edilmemişse null.</summary>
    public Point? Location { get; private set; }

    private Place() { }

    public static Place Create(string name, PlaceAddress? address = null, string? type = null, string? phone = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var place = new Place
        {
            PublicId = PublicIdGenerator.New("place"),
            Name = name.Trim(),
        };
        place.Apply(address, type, phone);
        return place;
    }

    public void Update(string name, PlaceAddress? address, string? type, string? phone)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Apply(address, type, phone);
    }

    /// <summary>Konumu ayarlar (boylam/enlem).</summary>
    public void SetLocation(double longitude, double latitude) =>
        Location = GeoFactory.Point(longitude, latitude);

    public void ClearLocation() => Location = null;

    private void Apply(PlaceAddress? a, string? type, string? phone)
    {
        Street1 = a?.Street1?.Trim();
        Street2 = a?.Street2?.Trim();
        Neighborhood = a?.Neighborhood?.Trim();
        District = a?.District?.Trim();
        City = a?.City?.Trim();
        Province = a?.Province?.Trim();
        PostalCode = a?.PostalCode?.Trim();
        Building = a?.Building?.Trim();
        Country = a?.Country?.Trim();
        SecurityAccessCode = a?.SecurityAccessCode?.Trim();
        Type = type?.Trim();
        Phone = phone?.Trim();
    }
}
