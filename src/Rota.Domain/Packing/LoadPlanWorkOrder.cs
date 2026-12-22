namespace Rota.Domain.Packing;

/// <summary>
/// Yükleme iş emri alanları. Planla birlikte saklanır; PDF bunları başlıkta gösterir ve imza
/// kutularına sorumluların adını basar. Hepsi isteğe bağlıdır.
/// </summary>
public sealed record LoadPlanWorkOrder(
    string? Reference = null, string? ContainerNumber = null, string? SealNumber = null,
    DateOnly? LoadingDate = null, string? Materials = null,
    string? WarehouseResponsible = null, string? ExportResponsible = null, string? Notes = null,
    string? Plate = null, string? TrailerPlate = null, string? DriverName = null,
    string? LoadingPlace = null, string? DeliveryPlace = null,
    string? LoadingCountry = null, string? DeliveryCountry = null)
{
    public const int MaxFieldLength = 200;
    public const int MaxTextLength = 2_000;

    private IEnumerable<string?> ShortFields() =>
    [
        Reference, ContainerNumber, SealNumber, WarehouseResponsible, ExportResponsible,
        Plate, TrailerPlate, DriverName, LoadingPlace, DeliveryPlace, LoadingCountry, DeliveryCountry,
    ];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => LoadingDate is null
        && ShortFields().Append(Materials).Append(Notes).All(string.IsNullOrWhiteSpace);

    /// <summary>Sınırı aşan alan yok mu (kırpıldıktan sonra)?</summary>
    public bool FitsLimits() =>
        ShortFields().All(f => (f?.Trim().Length ?? 0) <= MaxFieldLength)
        && new[] { Materials, Notes }.All(f => (f?.Trim().Length ?? 0) <= MaxTextLength);

    /// <summary>Alanları kırpar, boşları null yapar.</summary>
    public LoadPlanWorkOrder Normalized()
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        return new(
            Clean(Reference), Clean(ContainerNumber), Clean(SealNumber), LoadingDate, Clean(Materials),
            Clean(WarehouseResponsible), Clean(ExportResponsible), Clean(Notes),
            Clean(Plate), Clean(TrailerPlate), Clean(DriverName), Clean(LoadingPlace), Clean(DeliveryPlace),
            Clean(LoadingCountry), Clean(DeliveryCountry));
    }
}
