using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Dönem işleminin sonucu; başarısızsa gerekçesi.</summary>
public sealed record PeriodResult(bool Success, string? Error = null)
{
    public static PeriodResult Ok { get; } = new(true);
    public static PeriodResult Fail(string error) => new(false, error);
}

/// <summary>Kapanışta yazılan tek bir devir satırı — önizlemede de aynı liste döner.</summary>
public sealed record ClosingLine(
    string DebitAccountCode, string CreditAccountCode, long Amount, string Description);

/// <summary>
/// Yıl sonu kapanış sonucu.
/// </summary>
/// <param name="GrossProfit">Vergi karşılığı öncesi dönem kârı (zararda negatif).</param>
/// <param name="TaxProvision">Ayrılan vergi karşılığı.</param>
/// <param name="NetProfit">Özkaynağa aktarılan net tutar (zararda negatif).</param>
/// <param name="Lines">Yazılan (ya da önizlenen) devir satırları, sırasıyla.</param>
public sealed record YearEndCloseResult(
    int Year, bool Posted, long GrossProfit, long TaxProvision, long NetProfit,
    IReadOnlyList<ClosingLine> Lines, string? Error = null)
{
    public bool Success => Error is null;

    public static YearEndCloseResult Fail(int year, string error) =>
        new(year, false, 0, 0, 0, [], error);
}

/// <summary>
/// Muhasebe dönemi yönetimi ve yıl sonu kapanışı.
///
/// <para><b>Neden servis:</b> dönem kilidi tek bir yerden — <c>LedgerService</c>'in kayıt
/// kapısından — sorulmalı, yoksa her çağıran kendi kontrolünü yazar ve biri unutur.
/// Kapanış ise on beş kadar devir satırının belirli bir sırayla yazılmasıdır; sırayı
/// ekranda tekrarlamak yanlış bilanço üretirdi.</para>
/// </summary>
public interface IAccountingPeriodService
{
    /// <summary>
    /// Verilen tarihe kayıt atılabilir mi. Dönem satırı yoksa <c>true</c> — kilit ancak
    /// bilinçli kapatmayla doğar, her ayı önceden açmak gerekmez.
    /// </summary>
    Task<bool> IsOpenAsync(DateOnly date, CancellationToken ct = default);

    /// <summary>Bir yılın 12 dönemini (varsa mevcut hâlleriyle) döndürür.</summary>
    Task<IReadOnlyList<AccountingPeriod>> GetYearAsync(int year, CancellationToken ct = default);

    /// <summary>
    /// Dönemi kapatır; <paramref name="hardLock"/> ise beyan verilmiş sayıp kilitler.
    /// Kilitli dönem yeniden kapatılamaz.
    /// </summary>
    Task<PeriodResult> CloseAsync(int year, int month, bool hardLock = false, string? notes = null, CancellationToken ct = default);

    /// <summary>Kapalı dönemi gerekçesiyle yeniden açar. Kilitli dönem açılmaz.</summary>
    Task<PeriodResult> ReopenAsync(int year, int month, string reason, CancellationToken ct = default);

    /// <summary>
    /// Yıl sonu kapanışı: sonuç hesapları 690'a, 690 vergi karşılığından geçip 692'ye,
    /// 692 de 590/591 üzerinden özkaynağa devredilir. <paramref name="post"/> false ise
    /// yalnızca hesaplanır — muhasebeye yazmadan önce görmek için.
    /// </summary>
    Task<YearEndCloseResult> RunYearEndCloseAsync(
        int year, long taxProvision = 0, bool post = true, CancellationToken ct = default);

    /// <summary>
    /// Dönem sonucunu geçmiş yıllara aktarır (590 → 570, 591 → 580). Genel kurul kâr
    /// dağıtımına karar verdikten sonra, yeni yılın açılışında yapılır; yapılmazsa 590
    /// yıllar boyunca birikir ve hangi yılın kârı olduğu kaybolur.
    /// </summary>
    Task<PeriodResult> TransferToRetainedEarningsAsync(
        int year, bool post = true, CancellationToken ct = default);
}
