using Rota.Domain.Ledger;

namespace Rota.Application.Common.Interfaces;

/// <summary>İçe aktarma sonucu.</summary>
/// <param name="Duplicates">Aynı ekstre yeniden yüklendiğinde atlanan satır sayısı.</param>
public sealed record StatementImportResult(
    int Imported, int Duplicates, int AutoMatched, IReadOnlyList<string> Errors)
{
    public static StatementImportResult Empty { get; } = new(0, 0, 0, []);
}

public sealed record MatchResult(bool Success, string? Error = null)
{
    public static MatchResult Ok { get; } = new(true);
    public static MatchResult Fail(string error) => new(false, error);
}

/// <summary>
/// Banka ekstresi içe aktarma ve eşleştirme.
///
/// <para><b>Kapsam notu:</b> banka API'si ve MT940 ayrı bir entegrasyon işidir; burada
/// bankaların ortak paydası olan CSV desteklenir. Format sabittir ve içe aktarma ekranında
/// yazılıdır — her bankanın kendi kolon sırasını tahmin etmeye çalışmak sessiz hata
/// üretir.</para>
/// </summary>
public interface IBankStatementService
{
    /// <summary>
    /// CSV ekstresini içe aktarır: <c>tarih;açıklama;tutar;referans;bakiye</c>.
    /// Mükerrer satırlar parmak iziyle atlanır.
    /// </summary>
    Task<StatementImportResult> ImportCsvAsync(
        Guid bankAccountId, string csv, bool autoMatch = true, CancellationToken ct = default);

    /// <summary>Bir hareket için eşleşme adaylarını puanlarıyla döndürür.</summary>
    Task<IReadOnlyList<MatchSuggestion>> SuggestAsync(Guid transactionId, CancellationToken ct = default);

    /// <summary>Hareketi belgeye bağlar ve muhasebe kaydını atar.</summary>
    Task<MatchResult> MatchAsync(
        Guid transactionId, Guid targetId, string targetType, CancellationToken ct = default);

    /// <summary>Eşleşmeyi geri alır (muhasebe kaydı ters kayıtla kapatılır).</summary>
    Task<MatchResult> UnmatchAsync(Guid transactionId, CancellationToken ct = default);

    /// <summary>Banka masrafı/faiz gibi eşleşmeyecek hareketi işaretler ve giderleştirir.</summary>
    Task<MatchResult> IgnoreAsync(Guid transactionId, string reason, CancellationToken ct = default);
}
