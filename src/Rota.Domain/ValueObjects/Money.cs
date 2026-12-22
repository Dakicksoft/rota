namespace Rota.Domain.ValueObjects;

/// <summary>
/// Para değeri — tutar her zaman <b>minör birim</b> (kuruş) olarak <see cref="long"/> saklanır;
/// kayan nokta yuvarlama hatalarından kaçınmak için finansal hesaplamalarda tam sayı kullanılır.
/// Varsayılan para birimi TRY.
/// </summary>
public sealed class Money : ValueObject
{
    public const string DefaultCurrency = "TRY";

    /// <summary>Minör birim cinsinden tutar (ör. 1.234,56 TL → 123456).</summary>
    public long Amount { get; }

    /// <summary>ISO 4217 para birimi kodu (ör. "TRY").</summary>
    public string Currency { get; }

    private Money()
    {
        Currency = DefaultCurrency;
    }

    public Money(long amount, string currency = DefaultCurrency)
    {
        if (string.IsNullOrWhiteSpace(currency) || currency.Length != 3)
            throw new ArgumentException("Para birimi 3 harfli ISO 4217 kodu olmalıdır.", nameof(currency));

        Amount = amount;
        Currency = currency.ToUpperInvariant();
    }

    public static Money Zero(string currency = DefaultCurrency) => new(0, currency);

    /// <summary>Majör birimden (ör. 12.34 TL) oluşturur; en yakın kuruşa yuvarlar.</summary>
    public static Money FromMajor(decimal major, string currency = DefaultCurrency) =>
        new((long)Math.Round(major * 100m, MidpointRounding.AwayFromZero), currency);

    /// <summary>Majör birim (TL) cinsinden ondalık değeri döner.</summary>
    public decimal ToMajor() => Amount / 100m;

    public Money Add(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(Amount + other.Amount, Currency);
    }

    public Money Subtract(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(Amount - other.Amount, Currency);
    }

    public Money Multiply(int factor) => new(Amount * factor, Currency);

    private void EnsureSameCurrency(Money other)
    {
        if (!string.Equals(Currency, other.Currency, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Farklı para birimleri toplanamaz: {Currency} ve {other.Currency}.");
    }

    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return Amount;
        yield return Currency;
    }

    public override string ToString() => $"{ToMajor():0.00} {Currency}";
}
