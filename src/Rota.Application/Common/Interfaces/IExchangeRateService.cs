using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Kur çekme sonucu.</summary>
/// <param name="RateDate">Bültenin tarihi — istenen günden geriye düşülmüş olabilir.</param>
public sealed record RateSyncResult(
    bool Success, DateOnly? RateDate, int Imported, int Updated, string? Error = null)
{
    public static RateSyncResult Fail(string error) => new(false, null, 0, 0, error);
}

/// <summary>
/// Kur tablosu.
///
/// <para><b>Neden servis:</b> "bugünün kuru" sanıldığı kadar basit değil. TCMB hafta sonu
/// ve resmî tatilde bülten yayımlamaz; pazar günü kesilen bir faturaya kur bulunamazsa
/// işlem durur. Mevzuat da bu durumda son yayımlanan kuru kabul eder — bu geri düşme
/// kuralı tek yerde durmalı.</para>
/// </summary>
public interface IExchangeRateService
{
    /// <summary>
    /// Belirtilen güne ait kur kaydını döndürür. O gün bülten yoksa <paramref name="lookbackDays"/>
    /// gün geriye kadar en son yayımlanan bültene düşer.
    /// </summary>
    Task<ExchangeRate?> GetAsync(
        string currency, DateOnly date, int lookbackDays = 10, CancellationToken ct = default);

    /// <summary>
    /// Çevrim kurunu döndürür; yerel para için 1. Kur bulunamazsa <c>null</c> — çağıran
    /// işlemi durdurmalı, uydurma kurla kayıt atmamalı.
    /// </summary>
    Task<decimal?> GetRateAsync(
        string? currency, DateOnly date, RateKind kind = RateKind.ForexBuying,
        CancellationToken ct = default);

    /// <summary>Bir tarih aralığındaki kayıtlı kurlar — ekran ve rapor için.</summary>
    Task<IReadOnlyList<ExchangeRate>> ListAsync(
        DateOnly from, DateOnly to, string? currency = null, CancellationToken ct = default);

    /// <summary>
    /// TCMB günlük bültenini çeker ve kaydeder. Bülten yoksa (hafta sonu/tatil) geriye
    /// düşerek en son bülteni alır.
    /// </summary>
    Task<RateSyncResult> SyncFromTcmbAsync(DateOnly? date = null, CancellationToken ct = default);

    /// <summary>
    /// Kuru elle girer ya da günceller — sözleşmede sabitlenmiş kur da böyle kaydedilir.
    /// </summary>
    Task<ExchangeRate> UpsertAsync(
        string currency, DateOnly date, decimal forexBuying, decimal? forexSelling = null,
        decimal? banknoteBuying = null, decimal? banknoteSelling = null, int unit = 1,
        CancellationToken ct = default);
}
