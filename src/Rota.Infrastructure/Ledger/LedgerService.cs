using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Çift taraflı muhasebe motoru. Tüm otomatik kayıtlar (fatura, tahsilat, cüzdan, mağaza satışı)
/// buradan geçer; hesap bakiyeleri yalnızca kayıtla birlikte hareket eder.
/// </summary>
public sealed class LedgerService(
    IApplicationDbContext db, IDateTime dateTime, IExchangeRateService exchangeRates,
    INumberSequenceService numbers) : ILedgerService
{
    public async Task<LedgerJournal> CreateJournalEntryAsync(
        JournalEntryRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.Amount);

        if (string.Equals(request.DebitAccountCode, request.CreditAccountCode, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Borç ve alacak hesabı aynı olamaz.");

        var debit = await GetOrCreateAccountAsync(request.DebitAccountCode, cancellationToken);
        var credit = await GetOrCreateAccountAsync(request.CreditAccountCode, cancellationToken);

        var entryDate = request.EntryDate ?? DateOnly.FromDateTime(dateTime.Now);
        await EnsurePeriodOpenAsync(entryDate, request.Type, cancellationToken);

        var rate = await ResolveRateAsync(request, entryDate, cancellationToken);

        var journal = LedgerJournal.Create(
            await NextJournalNumberAsync(cancellationToken),
            debit.Id, credit.Id, request.Amount, entryDate,
            request.Type, request.Description, request.Currency, request.Reference,
            request.SourceId, request.SourceType, request.TransactionId, request.IsSystemEntry,
            rate);

        db.LedgerJournals.Add(journal);

        // Önbelleklenmiş bakiyeler kayıtla aynı işlem sınırında hareket eder; normal-bakiye kuralı
        // entity içinde tek yerde uygulanır. Bakiye daima yerel para cinsindendir — döviz tutarı
        // TL tutarıyla toplanırsa mizan anlamını yitirir.
        debit.ApplyEntry(journal.BaseAmount, debit: true);
        credit.ApplyEntry(journal.BaseAmount, debit: false);

        return journal;
    }

    /// <summary>
    /// Kapalı ya da kilitli döneme kayıt atılmasını engeller. Dönem satırı yoksa dönem açıktır —
    /// kilit ancak bilinçli kapatmayla doğar.
    ///
    /// <para>Kapanış fişleri muaftır: aralık ayı kapatıldıktan sonra yıl sonu kapanışı
    /// çalıştırılabilmeli, yoksa muhasebeci kendi kilidine takılır. Kapanışın iki kez
    /// yazılmasını <c>AccountingPeriodService</c> ayrıca engelliyor.</para>
    /// </summary>
    private async Task EnsurePeriodOpenAsync(
        DateOnly entryDate, JournalEntryType type, CancellationToken cancellationToken)
    {
        if (type == JournalEntryType.Closing) return;

        var key = (entryDate.Year, entryDate.Month);

        // Servis scoped; toplu tahakkuklarda (amortisman, bordro) aynı dönem yüzlerce kez
        // sorulacağı için sonuç istek boyunca hatırlanır.
        if (!_periodCache.TryGetValue(key, out var acceptsEntries))
        {
            var period = await db.AccountingPeriods.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Year == key.Year && p.Month == key.Month, cancellationToken);

            acceptsEntries = period?.AcceptsEntries ?? true;
            _periodCache[key] = acceptsEntries;

            if (!acceptsEntries) _periodLabels[key] = $"{period!.Label} ({AccountingPeriod.StatusLabel(period.Status)})";
        }

        if (acceptsEntries) return;

        throw new InvalidOperationException(
            $"{_periodLabels[key]} dönemine kayıt atılamaz. "
            + "Düzeltmeyi cari döneme ters kayıtla yapın ya da dönemi yeniden açın.");
    }

    private readonly Dictionary<(int Year, int Month), bool> _periodCache = [];
    private readonly Dictionary<(int Year, int Month), string> _periodLabels = [];

    /// <summary>
    /// Çevrim kuru: istekte verilmişse o, yoksa kayıt tarihinin TCMB döviz alış kuru.
    /// Döviz kaydı için kur bulunamazsa işlem durur — uydurma kurla yazılan kayıt
    /// sessizce yanlış bir mizan üretir, hatası aylar sonra ortaya çıkar.
    /// </summary>
    private async Task<decimal> ResolveRateAsync(
        JournalEntryRequest request, DateOnly entryDate, CancellationToken cancellationToken)
    {
        if (ExchangeRate.IsBase(request.Currency)) return 1m;
        if (request.ExchangeRate is { } given && given > 0) return given;

        var rate = await exchangeRates.GetRateAsync(
            request.Currency, entryDate, RateKind.ForexBuying, cancellationToken);

        return rate ?? throw new InvalidOperationException(
            $"{entryDate:dd.MM.yyyy} tarihi için {request.Currency} kuru bulunamadı; "
            + "kur tablosunu güncelleyin.");
    }

    public async Task<LedgerAccount> GetOrCreateAccountAsync(string code, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var normalized = code.Trim();

        var account = await db.LedgerAccounts.FirstOrDefaultAsync(a => a.Code == normalized, cancellationToken);
        if (account is not null) return account;

        // Bilinen bir Tekdüzen kodu ise adı/türü plandan gelir; değilse varsayılan olarak aktif
        // kabul edilir — bilinmeyen kod sessizce yanlış türde bir hesap yaratmasın diye ad da kodun
        // kendisi olur ve konsolda hemen fark edilir.
        var known = ChartOfAccounts.Defaults.FirstOrDefault(d => d.Code == normalized);
        var created = known.Code is not null
            ? LedgerAccount.Create(known.Code, known.Name, known.Type, isSystemAccount: true)
            : LedgerAccount.Create(normalized, normalized, AccountType.Asset);

        db.LedgerAccounts.Add(created);
        return created;
    }

    public async Task<int> ProvisionDefaultAccountsAsync(CancellationToken cancellationToken = default)
    {
        var existing = await db.LedgerAccounts.Select(a => a.Code).ToListAsync(cancellationToken);
        var missing = ChartOfAccounts.Defaults.Where(d => !existing.Contains(d.Code)).ToList();

        foreach (var (code, name, type) in missing)
            db.LedgerAccounts.Add(LedgerAccount.Create(code, name, type, isSystemAccount: true));

        if (missing.Count > 0) await db.SaveChangesAsync(cancellationToken);
        return missing.Count;
    }

    public async Task<long> RecalculateBalanceAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        var account = await db.LedgerAccounts.FirstOrDefaultAsync(a => a.Id == accountId, cancellationToken);
        if (account is null) return 0;

        var debits = await db.LedgerJournals
            .Where(j => j.DebitAccountId == accountId)
            .SumAsync(j => (long?)j.BaseAmount, cancellationToken) ?? 0;

        var credits = await db.LedgerJournals
            .Where(j => j.CreditAccountId == accountId)
            .SumAsync(j => (long?)j.BaseAmount, cancellationToken) ?? 0;

        var balance = LedgerAccount.IsDebitNormal(account.Type) ? debits - credits : credits - debits;
        account.SetBalance(balance);
        await db.SaveChangesAsync(cancellationToken);
        return balance;
    }

    /// <summary>
    /// Sıradaki yevmiye numarası (<c>YEV-00001</c>). Sayaç tablosundan gelir: eskiden
    /// kayıt sayısından türetiliyordu ve iki eşzamanlı fiş sessizce aynı numarayı
    /// alabiliyordu. Mükerrer yevmiye numarası denetimde ciddi bir bulgudur.
    /// </summary>
    private async Task<string> NextJournalNumberAsync(CancellationToken cancellationToken) =>
        DocumentNumbers.Journal(
            await numbers.NextAsync(NumberSequenceKinds.Journal, ct: cancellationToken));
}
