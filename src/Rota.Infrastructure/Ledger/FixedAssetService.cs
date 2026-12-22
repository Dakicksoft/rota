using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Ledger;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Sabit kıymet kartı, aylık amortisman tahakkuku ve elden çıkarma.
/// </summary>
public sealed class FixedAssetService(
    IApplicationDbContext db, ILedgerService ledger, INumberSequenceService numbers,
    IDateTime dateTime) : IFixedAssetService
{
    private const string SourceType = "fixed-asset";

    public async Task<FixedAsset> CreateAsync(
        string name, AssetClass assetClass, DateOnly acquiredOn, long cost, int usefulLifeYears,
        DepreciationMethod method = DepreciationMethod.StraightLine, long salvageValue = 0,
        Guid? vehicleId = null, string? serialNumber = null, string? location = null,
        string? notes = null, bool postAcquisition = true, CancellationToken ct = default)
    {
        var asset = FixedAsset.Create(
            await NextNumberAsync(acquiredOn, ct), name, assetClass, acquiredOn, cost,
            usefulLifeYears, method, salvageValue, vehicleId, serialNumber, location,
            notes: notes);

        db.FixedAssets.Add(asset);

        // Aktifleştirme: araç alımı gider değildir, varlıktır. Gidere yazılırsa o yılın
        // kârı gerçekdışı düşük çıkar ve bilançoda varlık görünmez.
        if (postAcquisition)
            await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
                asset.AssetAccountCode, ChartOfAccounts.AccountsPayable, cost,
                $"Sabit kıymet {asset.Number} — {asset.Name} aktifleştirme",
                JournalEntryType.General, acquiredOn, asset.Currency, asset.Number,
                asset.Id, SourceType), ct);

        await db.SaveChangesAsync(ct);
        return asset;
    }

    public async Task<DepreciationRunResult> RunDepreciationAsync(
        int year, int month, bool post = true, CancellationToken ct = default)
    {
        if (month is < 1 or > 12)
            return DepreciationRunResult.Empty(year, month) with { Skipped = ["Geçersiz ay."] };

        var assets = await db.FixedAssets
            .Where(a => a.Status == FixedAssetStatus.Active)
            .ToListAsync(ct);

        var skipped = new List<string>();
        var entries = new List<DepreciationEntry>();
        var total = 0L;

        foreach (var asset in assets)
        {
            if (!asset.CanDepreciate(year, month))
            {
                skipped.Add($"{asset.Number}: dönem uygun değil ya da zaten işlenmiş.");
                continue;
            }

            var amount = AmountFor(asset, year, month);
            if (amount <= 0)
            {
                skipped.Add($"{asset.Number}: bu dönemde amortisman doğmuyor.");
                continue;
            }

            // Kalan amortismana tabi tutarı aşamaz; son ay küsuratı burada kapanır.
            amount = Math.Min(amount, asset.DepreciableAmount - asset.AccumulatedDepreciation);
            total += amount;

            if (!post) continue;

            asset.ApplyDepreciation(amount, year, month);

            entries.Add(DepreciationEntry.Create(
                asset.Id, year, month, amount, asset.AccumulatedDepreciation, asset.BookValue));

            await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
                asset.ExpenseAccountCode, asset.AccumulatedAccountCode, amount,
                $"Amortisman {year}/{month:00} — {asset.Name}", JournalEntryType.General,
                LastDayOf(year, month), asset.Currency, asset.Number, asset.Id, SourceType), ct);
        }

        if (post && entries.Count > 0)
        {
            db.DepreciationEntries.AddRange(entries);
            await db.SaveChangesAsync(ct);
        }

        var processed = post ? entries.Count : assets.Count - skipped.Count;
        return new DepreciationRunResult(year, month, processed, total, skipped);
    }

    public async Task<AssetResult> DisposeAsync(
        Guid assetId, DateOnly disposedOn, long proceeds,
        string cashAccountCode = ChartOfAccounts.Bank, CancellationToken ct = default)
    {
        var asset = await db.FixedAssets.FirstOrDefaultAsync(a => a.Id == assetId, ct);
        if (asset is null) return AssetResult.Fail("Sabit kıymet bulunamadı.");

        var bookValue = asset.BookValue;
        var accumulated = asset.AccumulatedDepreciation;

        if (!asset.Dispose(disposedOn, proceeds))
            return AssetResult.Fail("Kıymet zaten elden çıkarılmış.");

        // Kıymet çıkışı üç hareket doğurur: birikmiş amortisman kapanır, maliyet düşer,
        // tahsil edilen bedel kasaya girer. Aradaki fark olağandışı kâr ya da zarardır.
        if (accumulated > 0)
            await PostAsync(asset, asset.AccumulatedAccountCode, asset.AssetAccountCode,
                accumulated, "birikmiş amortisman kapanışı", disposedOn, ct);

        if (proceeds > 0)
            await PostAsync(asset, cashAccountCode, asset.AssetAccountCode,
                Math.Min(proceeds, bookValue), "satış bedeli", disposedOn, ct);

        var gain = proceeds - bookValue;

        if (gain > 0)
            await PostAsync(asset, cashAccountCode, ChartOfAccounts.ExtraordinaryIncome,
                gain, "satış kârı", disposedOn, ct);
        else if (gain < 0)
            await PostAsync(asset, ChartOfAccounts.ExtraordinaryExpense, asset.AssetAccountCode,
                -gain, "satış zararı", disposedOn, ct);

        await db.SaveChangesAsync(ct);
        return AssetResult.Ok;
    }

    public async Task<IReadOnlyList<DepreciationYear>> ScheduleAsync(
        Guid assetId, CancellationToken ct = default)
    {
        var asset = await db.FixedAssets.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == assetId, ct);

        return asset?.Schedule() ?? [];
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Dönemin tutarı: yıllık plandan o yılın satırı bulunur, aya bölünür. Yıllık plan
    /// kıst ve azalan bakiyeler kurallarını zaten içerir.
    /// </summary>
    private static long AmountFor(FixedAsset asset, int year, int month)
    {
        var schedule = asset.Schedule();
        var row = schedule.FirstOrDefault(r => r.Year == year);

        return row is null ? 0 : DepreciationSchedule.MonthlyAmount(row, month);
    }

    private Task PostAsync(
        FixedAsset asset, string debit, string credit, long amount, string what,
        DateOnly date, CancellationToken ct) =>
        ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            debit, credit, amount, $"Sabit kıymet {asset.Number} — {what}",
            JournalEntryType.General, date, asset.Currency, asset.Number,
            asset.Id, SourceType), ct);

    private static DateOnly LastDayOf(int year, int month) =>
        new(year, month, DateTime.DaysInMonth(year, month));

    private async Task<string> NextNumberAsync(DateOnly date, CancellationToken ct) =>
        DocumentNumbers.FixedAsset(date.Year,
            await numbers.NextAsync(NumberSequenceKinds.FixedAsset, date.Year, ct));
}
