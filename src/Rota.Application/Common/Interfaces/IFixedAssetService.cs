using Rota.Domain.Entities;
using Rota.Domain.Ledger;

namespace Rota.Application.Common.Interfaces;

/// <summary>İşlemin sonucu; başarısızsa gerekçesi.</summary>
public sealed record AssetResult(bool Success, string? Error = null)
{
    public static AssetResult Ok { get; } = new(true);
    public static AssetResult Fail(string error) => new(false, error);
}

/// <summary>Bir dönemin amortisman çalıştırma sonucu.</summary>
/// <param name="Skipped">Dönemi zaten işlenmiş ya da uygun olmayan kıymetler.</param>
public sealed record DepreciationRunResult(
    int Year, int Month, int Processed, long TotalAmount, IReadOnlyList<string> Skipped)
{
    public static DepreciationRunResult Empty(int year, int month) => new(year, month, 0, 0, []);
}

/// <summary>
/// Sabit kıymet ve amortisman.
///
/// <para><b>Neden servis:</b> aktifleştirme, aylık tahakkuk ve elden çıkarma birbirinden
/// farklı üç yevmiye deseni doğurur. Elden çıkarmada üç hesap birden hareket eder
/// (maliyet, birikmiş amortisman, kâr/zarar) ve sırayı ekranda tekrarlamak yanlış
/// bilanço üretirdi.</para>
/// </summary>
public interface IFixedAssetService
{
    /// <summary>
    /// Kıymeti aktifleştirir. <paramref name="postAcquisition"/> true ise iktisap kaydı
    /// da yazılır (kıymet hesabı borç / satıcı alacak); kıymet zaten deftere girmişse
    /// (ör. fatura üzerinden) false geçilir.
    /// </summary>
    Task<FixedAsset> CreateAsync(
        string name, AssetClass assetClass, DateOnly acquiredOn, long cost, int usefulLifeYears,
        DepreciationMethod method = DepreciationMethod.StraightLine, long salvageValue = 0,
        Guid? vehicleId = null, string? serialNumber = null, string? location = null,
        string? notes = null, bool postAcquisition = true, CancellationToken ct = default);

    /// <summary>
    /// Bir dönemin amortismanını tüm aktif kıymetler için tahakkuk ettirir. Aynı dönem
    /// iki kez çalıştırılırsa ikinci çalıştırma hiçbir şey yazmaz.
    /// </summary>
    /// <param name="post">
    /// <c>false</c> ise yalnızca hesaplar — muhasebeye yazmadan önce görmek için.
    /// </param>
    Task<DepreciationRunResult> RunDepreciationAsync(
        int year, int month, bool post = true, CancellationToken ct = default);

    /// <summary>
    /// Kıymeti elden çıkarır: birikmiş amortisman ve maliyet kapatılır, satış bedeli
    /// kasaya/bankaya girer, aradaki fark 679 kâr ya da 689 zarar olarak yazılır.
    /// </summary>
    Task<AssetResult> DisposeAsync(
        Guid assetId, DateOnly disposedOn, long proceeds,
        string cashAccountCode = ChartOfAccounts.Bank, CancellationToken ct = default);

    /// <summary>Kıymetin ömrü boyunca amortisman tablosu — ekranda gösterilir.</summary>
    Task<IReadOnlyList<DepreciationYear>> ScheduleAsync(Guid assetId, CancellationToken ct = default);
}
