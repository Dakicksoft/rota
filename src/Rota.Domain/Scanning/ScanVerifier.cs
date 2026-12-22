using Rota.Domain.Entities;

namespace Rota.Domain.Scanning;

/// <summary>
/// Doğrulama için gereken koli bilgisi. Entity yerine sade bir kayıt: kural katmanı
/// veritabanı tipine bağlanmasın.
/// </summary>
/// <param name="DestinationId">Kolinin ineceği adres; null ise siparişin genel varışı.</param>
public sealed record ScannableParcel(
    Guid Id, string? Barcode, string? QrCode, Guid? DestinationId, string Name);

/// <summary>Okutmanın kararı ve eşleşen koli.</summary>
public sealed record ScanVerification(
    ParcelScanResult Result, Guid? ParcelId, string? ParcelName, string Message);

/// <summary>
/// Bir durakta beklenen ve okutulan kolilerin karşılaştırması.
/// </summary>
/// <param name="Missing">Beklenen ama okutulmamış koliler — araçta unutulan yük.</param>
/// <param name="Extra">Siparişe ait olmayan, yine de okutulmuş barkodlar.</param>
public sealed record ScanReconciliation(
    IReadOnlyList<ScannableParcel> Expected,
    IReadOnlyList<ScannableParcel> Scanned,
    IReadOnlyList<ScannableParcel> Missing,
    IReadOnlyList<string> Extra)
{
    public int ExpectedCount => Expected.Count;
    public int ScannedCount => Scanned.Count;
    public bool IsComplete => Missing.Count == 0 && Extra.Count == 0;
}

/// <summary>
/// Barkod okutma kuralları — saf, yan-etkisiz.
///
/// <para><b>Neden ayrı bir kural katmanı:</b> "doğru koli doğru durakta mı" sorusunun
/// cevabı sürücünün ekranında anında görünmeli ama aynı kural sonradan mutabakat
/// ekranında da uygulanmalı. İki yerde iki farklı kural, iki farklı doğru üretir.</para>
/// </summary>
public static class ScanVerifier
{
    /// <summary>
    /// Okutulan barkodu siparişin kolileriyle karşılaştırır.
    /// </summary>
    /// <param name="waypointPlaceId">
    /// Okutmanın yapıldığı durağın adresi. null ise durak kontrolü yapılmaz — yükleme
    /// sırasında koli henüz hiçbir durağa ait değildir.
    /// </param>
    /// <param name="alreadyScannedParcelIds">Bu aşamada bu durakta zaten okutulmuş koliler.</param>
    public static ScanVerification Verify(
        string? barcode,
        IReadOnlyList<ScannableParcel> orderParcels,
        Guid? waypointPlaceId = null,
        IReadOnlySet<Guid>? alreadyScannedParcelIds = null)
    {
        var normalized = ParcelScan.NormalizeBarcode(barcode);

        if (normalized.Length == 0)
            return new ScanVerification(
                ParcelScanResult.UnknownBarcode, null, null, "Barkod okunamadı.");

        var parcel = orderParcels.FirstOrDefault(p =>
            ParcelScan.NormalizeBarcode(p.Barcode) == normalized
            || ParcelScan.NormalizeBarcode(p.QrCode) == normalized);

        if (parcel is null)
            return new ScanVerification(
                ParcelScanResult.UnknownBarcode, null, null,
                "Bu barkod siparişin kolileri arasında yok.");

        // Mükerrer kontrolü durak kontrolünden önce: sürücü ikinci kez okuttuysa asıl
        // söylenmesi gereken budur.
        if (alreadyScannedParcelIds?.Contains(parcel.Id) == true)
            return new ScanVerification(
                ParcelScanResult.Duplicate, parcel.Id, parcel.Name,
                $"{parcel.Name} bu aşamada zaten okutulmuş.");

        // Kolinin varış adresi belirtilmemişse siparişin genel varışına gider; durak
        // uyuşmazlığından söz edilemez.
        if (waypointPlaceId is { } placeId
            && parcel.DestinationId is { } destination
            && destination != placeId)
        {
            return new ScanVerification(
                ParcelScanResult.WrongStop, parcel.Id, parcel.Name,
                $"{parcel.Name} bu durağa ait değil.");
        }

        return new ScanVerification(
            ParcelScanResult.Matched, parcel.Id, parcel.Name, $"{parcel.Name} doğrulandı.");
    }

    /// <summary>
    /// Durakta beklenen ve okutulan kolileri karşılaştırır: araçta unutulan ve fazladan
    /// okutulan ne varsa çıkarır.
    /// </summary>
    /// <param name="scannedParcelIds">Başarılı okutmalarda eşleşen koli kimlikleri.</param>
    /// <param name="unknownBarcodes">Eşleşmeyen barkodlar — fazla yük göstergesi.</param>
    public static ScanReconciliation Reconcile(
        IReadOnlyList<ScannableParcel> orderParcels,
        Guid? waypointPlaceId,
        IReadOnlySet<Guid> scannedParcelIds,
        IReadOnlyList<string>? unknownBarcodes = null)
    {
        // Durak verilmişse yalnızca oraya inecek koliler beklenir; verilmemişse
        // (ör. yükleme) siparişin tamamı.
        var expected = waypointPlaceId is { } placeId
            ? orderParcels.Where(p => p.DestinationId is null || p.DestinationId == placeId).ToList()
            : orderParcels.ToList();

        var scanned = expected.Where(p => scannedParcelIds.Contains(p.Id)).ToList();
        var missing = expected.Where(p => !scannedParcelIds.Contains(p.Id)).ToList();

        var extra = (unknownBarcodes ?? [])
            .Select(ParcelScan.NormalizeBarcode)
            .Where(b => b.Length > 0)
            .Distinct()
            .ToList();

        return new ScanReconciliation(expected, scanned, missing, extra);
    }
}
