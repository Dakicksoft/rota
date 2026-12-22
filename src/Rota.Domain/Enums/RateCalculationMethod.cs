namespace Rota.Domain.Enums;

/// <summary>
/// Fiyat hesaplama yöntemi (Fleetbase <c>rate_calculation_method</c>) — bir <c>ServiceRate</c>'in
/// taşıma ücretini nasıl hesapladığı.
/// </summary>
public enum RateCalculationMethod
{
    /// <summary>Sabit ücret (mesafeden bağımsız).</summary>
    FixedRate = 0,

    /// <summary>Taban + birim-mesafe başına ücret.</summary>
    PerMeter = 1,

    /// <summary>Taban + durak başına ücret.</summary>
    PerDrop = 2,

    /// <summary>Mesafe/bölge kademelerine göre (ServiceRateFee satırları).</summary>
    MultiZoneDistance = 3,

    /// <summary>Koli boyut/ağırlık kademelerine göre (ServiceRateParcelFee).</summary>
    Parcel = 4,

    /// <summary>Özel algoritma (şimdilik taban ücrete düşer — sonra genişletilir).</summary>
    Algorithm = 5,

    /// <summary>
    /// Navlun tarife matrisi: şehir çifti + taşıma modu + miktar kademesi. Tutar
    /// <c>FreightTariffResolver</c> tarafından çözülüp motora hazır verilir.
    /// </summary>
    FreightMatrix = 6,
}
