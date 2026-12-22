using Rota.Domain.Packing;

namespace Rota.Application.Common.Interfaces;

/// <summary>
/// Yüklenecek kalem. <see cref="Quantity"/> adet aynı ölçüde parça demektir; motor bunları
/// ayrı ayrı yerleştirir. Ölçüler mm, ağırlık kg.
/// </summary>
public sealed record CargoItemInput
{
    public required Guid Id { get; init; }
    public required string Label { get; init; }
    public required Dimensions3D Dimensions { get; init; }
    public required double WeightKg { get; init; }
    public int Quantity { get; init; } = 1;

    public string? Sku { get; init; }
    public StackingRule StackingRule { get; init; } = StackingRule.Stackable;
    public AllowedRotations AllowedRotations { get; init; } = AllowedRotations.RotateXY;
    public CargoHandlingClass HandlingClass { get; init; } = CargoHandlingClass.General;

    /// <summary>
    /// Bu parçanın <b>bir adedinin</b> üstüne binebilecek toplam azami ağırlık (kg) — yalnız
    /// <see cref="StackingRule.FragileTopOnly"/> için. Sınır, üstteki bütün yığının ağırlığına
    /// uygulanır (yük zincir boyunca aşağı aktarılır). Kırılgan parçada boş bırakılırsa parçanın
    /// kendi ağırlığı sınır sayılır.
    /// </summary>
    public double? MaxStackWeightOnTopKg { get; init; }

    /// <summary>
    /// Aynı kalemden (aynı <see cref="Id"/>) en fazla kaç adet üst üste dizilebilir. Null = kasa
    /// yüksekliği kadar; 1 = kendi cinsinin üstüne konmaz (yan yana dizilir).
    /// </summary>
    public int? MaxStackCount { get; init; }

    /// <summary>Kaynak koli (Fleet-Ops <c>Parcel</c>) — serbest planda null.</summary>
    public Guid? ParcelId { get; init; }

    /// <summary>Parçanın ait olduğu sipariş — çok siparişli seferlerde gruplama/renk için.</summary>
    public Guid? OrderId { get; init; }

    /// <summary>
    /// Teslim sırası (1 = ilk teslim edilecek). Verildiğinde motor <b>LIFO</b> yerleşimi uygular:
    /// önce teslim edilecek yük kapıya yakın kalır, sonrakiler içeriye istiflenir — böylece bir
    /// durakta boşaltma yapmak için arkadaki yükü indirmek gerekmez. Null ise sıra kısıtı uygulanmaz.
    /// </summary>
    public int? DeliverySequence { get; init; }
}

/// <summary>Aracın yük alanı ve kapasite sınırları.</summary>
public sealed record CargoBaySpec
{
    public required Dimensions3D Bay { get; init; }
    public required int MaxPayloadKg { get; init; }

    public int? MaxFrontAxleLoadKg { get; init; }
    public int? MaxRearAxleLoadKg { get; init; }

    /// <summary>Gerçek aks geometrisi ve dingil bölgeleri; null ise basit kaldıraç modeli kullanılır.</summary>
    public AxleProfile? Axles { get; init; }

    /// <summary>Kapı açıklığı — bundan büyük parça hiçbir yönde araca sokulamaz.</summary>
    public int? DoorWidthMm { get; init; }
    public int? DoorHeightMm { get; init; }

    /// <summary>
    /// Parça, kasaya <b>hangi yönde girdiyse o yönde</b> yerleştirilsin mi? Varsayılan
    /// <c>true</c>: yerleşim yönü kapıdan geçebilen yönlerle sınırlanır, çünkü dolu bir kasada
    /// parçayı içeride çevirmek çoğu zaman mümkün değildir. <c>false</c> yapıldığında yükleme
    /// ekibinin içeride döndürebileceği varsayılır (yüksek tavanlı/geniş kasalar).
    /// </summary>
    public bool RequireDoorCompatibleOrientation { get; init; } = true;
}

/// <summary>
/// Genel istif kuralları — kalemin kendi kuralına (<see cref="StackingRule"/>) ek olarak her
/// yığında geçerlidir. İkisi de varsayılan olarak açıktır.
/// </summary>
/// <param name="NoHeavyOnLight">Ağır yük, kendinden belirgin hafif (%10 + 0,5 kg payla) yükün üstüne konmaz.</param>
/// <param name="NoBigOnSmall">Taban alanı, altındaki en büyük yükün tabanını %5'ten fazla aşan yük onun üstüne konmaz (küçük kolilerin üstüne köprü kurulmaz).</param>
public sealed record StackingPolicy(bool NoHeavyOnLight = true, bool NoBigOnSmall = true)
{
    public static StackingPolicy Default { get; } = new();

    /// <summary>Hiçbir genel kural uygulanmaz — yalnız kalemlerin kendi kuralları.</summary>
    public static StackingPolicy None { get; } = new(false, false);
}

/// <summary>Yerleştirme motoruna verilen istek.</summary>
/// <param name="Options">Destek oranı, boşluk, yükleme kipi ve rota katılığı; null ise varsayılan.</param>
/// <param name="Fixed">
/// Yeri sabitlenmiş parçalar (elle yerleştirilip "sabitle" denenler). Motor bunlara dokunmaz:
/// kasada önceden duruyormuş gibi kabul eder, <see cref="Items"/> ise çevrelerine yerleşir.
/// Sonuçta sabit parçalar da yer alır.
/// </param>
/// <param name="Quick">Yalnız sabit varyasyonlar denenir, derin arama atlanır (çok adaylı karşılaştırmalar).</param>
public sealed record BinPackingRequest(
    CargoBaySpec Vehicle, IReadOnlyList<CargoItemInput> Items, StackingPolicy? Stacking = null,
    PackingOptions? Options = null, IReadOnlyList<PlacedItem>? Fixed = null,
    bool Quick = false);

/// <summary>
/// Yerleştirilmiş tek parça. İstifleme kuralı ve üst-yük sınırı burada taşınır: sonraki
/// parçalar yerleştirilirken "bunun üstüne konabilir mi" sorusu katalog aramadan yanıtlanır.
/// </summary>
public sealed record PlacedItem(
    Guid CargoItemId, string Label, Position3D Position, Dimensions3D OrientedDimensions,
    double WeightKg, int PackingSequence, Guid? ParcelId = null, Guid? OrderId = null, string? Sku = null,
    StackingRule StackingRule = StackingRule.Stackable, double? MaxStackWeightOnTopKg = null,
    int? DeliverySequence = null, AllowedRotations AllowedRotations = AllowedRotations.RotateXY);

/// <summary>Sığmayan parça ve nedeni — kullanıcıya "neden sığmadı" göstermek için.</summary>
public sealed record UnplacedItem(Guid CargoItemId, string Label, string Reason);

/// <summary>
/// Yükün ağırlık merkezi (mm, kasa köşesinden). <see cref="LateralOffsetPercent"/> merkezin
/// kasa orta ekseninden yanal sapmasıdır (%0 = tam ortada, %100 = duvara dayalı) — büyük yanal
/// sapma araç dengesini bozar. <see cref="LongitudinalPositionPercent"/> ise merkezin kasa boyunca
/// nerede olduğunu verir (%0 = kabine dayalı, %100 = kapıya dayalı).
/// </summary>
public sealed record CentreOfGravity(
    double XMm, double YMm, double ZMm,
    double LateralOffsetPercent, double LongitudinalPositionPercent);

public sealed record BinPackingResult(
    IReadOnlyList<PlacedItem> PlacedItems,
    IReadOnlyList<UnplacedItem> UnplacedItems,
    double VolumeUtilizationPercent,
    double WeightUtilizationPercent,
    double TotalWeightKg,
    bool IsAxleBalanceValid,
    double FrontAxleLoadKg,
    double RearAxleLoadKg,
    CentreOfGravity? CentreOfGravity = null);

/// <summary>
/// Kargoyu aracın kasasına 3 boyutlu yerleştirir. Uyarlamalar hızlı bir sezgiselden
/// (extreme-point) metasezgisele (tavlama benzetimi) kadar değişebilir; sözleşme aynı kalır.
/// </summary>
public interface IBinPackingEngine
{
    Task<BinPackingResult> PackAsync(BinPackingRequest request, CancellationToken cancellationToken = default);
}
