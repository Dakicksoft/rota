using Rota.Domain.Entities;

namespace Rota.Domain.Ledger;

/// <summary>Kur farkının yönünü belirleyen taraf.</summary>
public enum ExposureKind
{
    /// <summary>Döviz cinsinden alacak (120 Alıcılar) — kur yükselirse kâr.</summary>
    Receivable = 0,

    /// <summary>Döviz cinsinden borç (320 Satıcılar) — kur yükselirse zarar.</summary>
    Payable = 1,
}

/// <summary>
/// Kur farkı sonucu ve hangi hesapların hareket edeceği.
/// </summary>
/// <param name="AmountBase">Fark, yerel para biriminde kuruş — daima pozitif.</param>
/// <param name="IsGain">Kambiyo kârı mı, zararı mı.</param>
/// <param name="Exposure">Alacak mı borç mu — hesap eşlemesini belirler.</param>
public sealed record ExchangeDifference(long AmountBase, bool IsGain, ExposureKind Exposure)
{
    /// <summary>Kur değişmemişse ya da yuvarlamada eridiyse kayıt yazılmaz.</summary>
    public bool IsZero => AmountBase == 0;

    /// <summary>
    /// Farkın yevmiye kaydı. Karşı hesap daima cari hesabın kendisidir: nakit tarafı
    /// zaten ödeme günü kuruyla kaydedilmiştir, aradaki boşluk buraya düşer.
    /// </summary>
    public (string Debit, string Credit) Accounts => (Exposure, IsGain) switch
    {
        (ExposureKind.Receivable, true) => (ChartOfAccounts.AccountsReceivable, ChartOfAccounts.ForeignExchangeGains),
        (ExposureKind.Receivable, false) => (ChartOfAccounts.ForeignExchangeLosses, ChartOfAccounts.AccountsReceivable),
        (ExposureKind.Payable, true) => (ChartOfAccounts.AccountsPayable, ChartOfAccounts.ForeignExchangeGains),
        _ => (ChartOfAccounts.ForeignExchangeLosses, ChartOfAccounts.AccountsPayable),
    };

    public string Label => IsGain ? "kambiyo kârı" : "kambiyo zararı";
}

/// <summary>
/// Döviz çevrimi ve kur farkı — saf, yan-etkisiz.
///
/// <para><b>Neden gerekli:</b> yevmiye kaydı tutarı işlemin kendi para biriminde tutuyordu;
/// 1.000 USD ile 1.000 TL aynı hesapta toplanınca mizan anlamsızlaşır. Her kayıt artık
/// yerel para karşılığını da taşır ve bakiyeler o tutardan yürür.</para>
/// </summary>
public static class CurrencyConversion
{
    /// <summary>Döviz tutarını yerel paraya çevirir (kuruş → kuruş).</summary>
    /// <param name="amount">Döviz tutarı, kuruş.</param>
    /// <param name="rate">Bir birim dövizin yerel para karşılığı.</param>
    public static long ToBase(long amount, decimal rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rate);
        return (long)Math.Round(amount * rate, MidpointRounding.AwayFromZero);
    }

    /// <summary>Yerel para tutarını dövize çevirir.</summary>
    public static long FromBase(long amountBase, decimal rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rate);
        return (long)Math.Round(amountBase / rate, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// İki kur arasındaki farkı hesaplar. Hem ödeme anındaki kur farkı hem de dönem sonu
    /// değerlemesi aynı hesaptır: ikisi de "aynı döviz tutarı, iki farklı kur" sorusudur.
    /// </summary>
    /// <param name="amount">Döviz tutarı, kuruş.</param>
    /// <param name="bookedRate">Kaydedildiği andaki kur.</param>
    /// <param name="currentRate">Ödeme ya da değerleme günündeki kur.</param>
    /// <param name="exposure">Alacak mı borç mu.</param>
    public static ExchangeDifference Compute(
        long amount, decimal bookedRate, decimal currentRate, ExposureKind exposure)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);

        // Fark, iki çevrimin farkıdır — kur farkının çevrimi değil. Deftere hangi tutarlar
        // yazıldıysa aradaki boşluk tam olarak odur; tek kuruşluk yuvarlama sapması kalmaz.
        var raw = ToBase(amount, currentRate) - ToBase(amount, bookedRate);

        var isGain = exposure == ExposureKind.Receivable ? raw > 0 : raw < 0;
        return new ExchangeDifference(Math.Abs(raw), isGain, exposure);
    }

    /// <summary>
    /// Yerel para için kur aranmaz; 1 döner. Çağıranların her yerde aynı kontrolü
    /// tekrarlamaması için burada.
    /// </summary>
    public static decimal? ResolveRate(string? currency, decimal? rate) =>
        ExchangeRate.IsBase(currency) ? 1m : rate;
}
