using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Kur tablosu ve TCMB bülteni.
///
/// <para>Bülten yalnızca istendiğinde çekilir; uygulama kendiliğinden dışarı çıkmaz.
/// Kur sorgusu ise hiçbir zaman ağa gitmez — yalnızca kayıtlı bültenlerden okur, çünkü
/// muhasebe kaydı ağın çalışmasına bağlı olmamalı.</para>
/// </summary>
public sealed class ExchangeRateService(
    IApplicationDbContext db,
    HttpClient httpClient,
    IDateTime dateTime,
    ILogger<ExchangeRateService> logger) : IExchangeRateService
{
    public async Task<ExchangeRate?> GetAsync(
        string currency, DateOnly date, int lookbackDays = 10, CancellationToken ct = default)
    {
        var code = ExchangeRate.Normalize(currency);
        var earliest = date.AddDays(-Math.Max(0, lookbackDays));

        // Hafta sonu ve tatilde bülten yoktur; mevzuat son yayımlanan kuru kabul eder.
        return await db.ExchangeRates.AsNoTracking()
            .Where(r => r.Currency == code && r.RateDate <= date && r.RateDate >= earliest)
            .OrderByDescending(r => r.RateDate)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<decimal?> GetRateAsync(
        string? currency, DateOnly date, RateKind kind = RateKind.ForexBuying,
        CancellationToken ct = default)
    {
        if (ExchangeRate.IsBase(currency)) return 1m;

        var rate = await GetAsync(currency!, date, ct: ct);
        return rate?.PerUnit(kind);
    }

    public async Task<IReadOnlyList<ExchangeRate>> ListAsync(
        DateOnly from, DateOnly to, string? currency = null, CancellationToken ct = default)
    {
        var query = db.ExchangeRates.AsNoTracking()
            .Where(r => r.RateDate >= from && r.RateDate <= to);

        if (!string.IsNullOrWhiteSpace(currency))
        {
            var code = ExchangeRate.Normalize(currency);
            query = query.Where(r => r.Currency == code);
        }

        return await query
            .OrderByDescending(r => r.RateDate).ThenBy(r => r.Currency)
            .ToListAsync(ct);
    }

    public async Task<RateSyncResult> SyncFromTcmbAsync(
        DateOnly? date = null, CancellationToken ct = default)
    {
        var bulletin = await FetchAsync(date, ct);
        if (bulletin is null)
            return RateSyncResult.Fail("TCMB bülteni alınamadı.");

        var codes = bulletin.Rates.Select(r => r.Currency).ToList();

        var existing = await db.ExchangeRates
            .Where(r => r.RateDate == bulletin.Date && codes.Contains(r.Currency))
            .ToDictionaryAsync(r => r.Currency, ct);

        var imported = 0;
        var updated = 0;

        foreach (var row in bulletin.Rates)
        {
            if (existing.TryGetValue(row.Currency, out var record))
            {
                record.Update(row.ForexBuying, row.ForexSelling, row.BanknoteBuying,
                    row.BanknoteSelling, row.Unit, ExchangeRate.SourceTcmb, bulletin.BulletinNo);
                updated++;
                continue;
            }

            db.ExchangeRates.Add(ExchangeRate.Create(
                row.Currency, bulletin.Date, row.ForexBuying, row.ForexSelling,
                row.BanknoteBuying, row.BanknoteSelling, row.Unit,
                ExchangeRate.SourceTcmb, bulletin.BulletinNo));

            imported++;
        }

        await db.SaveChangesAsync(ct);

        logger.LogInformation("TCMB {Date} bülteni: {Imported} yeni, {Updated} güncel kur.",
            bulletin.Date, imported, updated);

        return new RateSyncResult(true, bulletin.Date, imported, updated);
    }

    public async Task<ExchangeRate> UpsertAsync(
        string currency, DateOnly date, decimal forexBuying, decimal? forexSelling = null,
        decimal? banknoteBuying = null, decimal? banknoteSelling = null, int unit = 1,
        CancellationToken ct = default)
    {
        var code = ExchangeRate.Normalize(currency);

        var record = await db.ExchangeRates
            .FirstOrDefaultAsync(r => r.Currency == code && r.RateDate == date, ct);

        if (record is null)
        {
            record = ExchangeRate.Create(code, date, forexBuying, forexSelling,
                banknoteBuying, banknoteSelling, unit, ExchangeRate.SourceManual);

            db.ExchangeRates.Add(record);
        }
        else
        {
            record.Update(forexBuying, forexSelling, banknoteBuying, banknoteSelling,
                unit, ExchangeRate.SourceManual, null);
        }

        await db.SaveChangesAsync(ct);
        return record;
    }

    /// <summary>
    /// Bülteni indirir. İstenen günde bülten yoksa (hafta sonu, tatil) TCMB 404 döner;
    /// beş güne kadar geriye gidilir — yılbaşı gibi uzun tatiller de kapsansın.
    /// </summary>
    private async Task<TcmbBulletin?> FetchAsync(DateOnly? date, CancellationToken ct)
    {
        var target = date ?? DateOnly.FromDateTime(dateTime.Now);

        for (var back = 0; back <= 5; back++)
        {
            var day = target.AddDays(-back);

            // Bugün istenmişse TCMB'nin "today" adresi kullanılır; gün içinde bülten
            // yayımlandığında tarihli adresten önce orası güncellenir.
            var url = TcmbRateParser.BuildUrl(date is null && back == 0 ? null : day);

            try
            {
                using var response = await httpClient.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode) continue;

                var xml = await response.Content.ReadAsStringAsync(ct);
                var bulletin = TcmbRateParser.Parse(xml);

                if (bulletin is not null) return bulletin;
            }
            catch (HttpRequestException ex)
            {
                logger.LogWarning(ex, "TCMB bülteni alınamadı: {Url}", url);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("TCMB bülteni zaman aşımına uğradı: {Url}", url);
            }
        }

        return null;
    }
}
