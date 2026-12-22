using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Common.Interfaces;

/// <summary>Yevmiye kaydı isteği — tutar kuruş.</summary>
public sealed record JournalEntryRequest(
    string DebitAccountCode,
    string CreditAccountCode,
    long Amount,
    string? Description = null,
    JournalEntryType Type = JournalEntryType.General,
    DateOnly? EntryDate = null,
    string Currency = "TRY",
    string? Reference = null,
    Guid? SourceId = null,
    string? SourceType = null,
    Guid? TransactionId = null,
    bool IsSystemEntry = true,
    /// <summary>
    /// Çevrim kuru. Verilmezse kayıt tarihinin TCMB döviz alış kuru kullanılır; belgenin
    /// kendi kuru varsa (fatura kesildiği gün sabitlenen kur) o geçilmeli.
    /// </summary>
    decimal? ExchangeRate = null);

/// <summary>
/// Çift taraflı muhasebenin <b>tek</b> giriş noktası. Doğrudan hesap bakiyesi değiştirmek yasaktır;
/// her bakiye değişimi bir yevmiye kaydıyla olur, böylece mizan her zaman dengede kalır.
/// </summary>
public interface ILedgerService
{
    /// <summary>
    /// Yevmiye kaydını oluşturur ve iki hesabın önbelleklenmiş bakiyesini günceller. Kaydı
    /// <c>SaveChanges</c>'siz bırakır — çağıran, kaydı kendi işlem sınırında kalıcılaştırır
    /// (fatura + kayıt gibi çok adımlı işlemlerin atomik kalması için).
    /// </summary>
    Task<LedgerJournal> CreateJournalEntryAsync(JournalEntryRequest request, CancellationToken cancellationToken = default);

    /// <summary>Hesabı koda göre bulur; yoksa varsayılan hesap planından oluşturur.</summary>
    Task<LedgerAccount> GetOrCreateAccountAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>Şirketin varsayılan hesap planını (Tekdüzen) idempotent kurar.</summary>
    Task<int> ProvisionDefaultAccountsAsync(CancellationToken cancellationToken = default);

    /// <summary>Bir hesabın bakiyesini yevmiye kayıtlarından yeniden hesaplar (mutabakat).</summary>
    Task<long> RecalculateBalanceAsync(Guid accountId, CancellationToken cancellationToken = default);
}
