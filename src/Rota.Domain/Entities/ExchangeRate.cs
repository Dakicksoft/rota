using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// TCMB'nin yayımladığı dört kur. Hangisinin kullanılacağı işleme göre değişir ve
/// vergi mevzuatında belirlidir: alacak ve borçlar <b>döviz alış</b>, kasadaki nakit
/// döviz <b>efektif alış</b> kuruyla değerlenir (VUK 280).
/// </summary>
public enum RateKind
{
    /// <summary>Döviz alış — alacak/borç değerlemesinin varsayılanı.</summary>
    ForexBuying = 0,

    /// <summary>Döviz satış.</summary>
    ForexSelling = 1,

    /// <summary>Efektif alış — kasadaki nakit döviz.</summary>
    BanknoteBuying = 2,

    /// <summary>Efektif satış.</summary>
    BanknoteSelling = 3,
}

/// <summary>
/// Bir para biriminin bir güne ait kuru.
///
/// <para><b>Neden ayrı tablo:</b> kur geçmişi tutulmazsa geçmiş bir faturanın hangi kurla
/// kaydedildiği bilinemez ve kur farkı hesaplanamaz. Fatura tarihindeki kur, ödeme
/// günündeki kurdan farklıdır; aradaki fark kambiyo kârı ya da zararıdır.</para>
///
/// <para>Kurlar <see cref="Unit"/> birim için verilir — TCMB JPY'yi 100 yen üzerinden
/// yayımlar. Hesaplamada daima <see cref="PerUnit"/> kullanılır.</para>
/// </summary>
public sealed class ExchangeRate : BaseAuditableEntity, ICompanyScoped
{
    /// <summary>Kurların çevrildiği yerel para birimi.</summary>
    public const string BaseCurrency = "TRY";

    /// <summary>TCMB günlük bülteni.</summary>
    public const string SourceTcmb = "tcmb";

    /// <summary>Elle girilen kur — sözleşmede sabitlenmiş kur da böyle kaydedilir.</summary>
    public const string SourceManual = "manual";

    public Guid CompanyId { get; set; }

    /// <summary>ISO 4217 kodu (USD, EUR).</summary>
    public string Currency { get; private set; } = null!;

    public DateOnly RateDate { get; private set; }

    /// <summary>Kurun kaç birim için verildiği (JPY'de 100).</summary>
    public int Unit { get; private set; } = 1;

    public decimal? ForexBuying { get; private set; }
    public decimal? ForexSelling { get; private set; }
    public decimal? BanknoteBuying { get; private set; }
    public decimal? BanknoteSelling { get; private set; }

    /// <summary>TCMB bülten numarası — hangi bültenden geldiğinin izi.</summary>
    public string? BulletinNo { get; private set; }

    public string Source { get; private set; } = SourceTcmb;

    private ExchangeRate() { }

    public static ExchangeRate Create(
        string currency, DateOnly rateDate, decimal? forexBuying, decimal? forexSelling = null,
        decimal? banknoteBuying = null, decimal? banknoteSelling = null,
        int unit = 1, string source = SourceTcmb, string? bulletinNo = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(unit);

        var code = Normalize(currency);

        if (code == BaseCurrency)
            throw new ArgumentException("Yerel para biriminin kuru tutulmaz.", nameof(currency));

        if (forexBuying is null && forexSelling is null && banknoteBuying is null && banknoteSelling is null)
            throw new ArgumentException("En az bir kur verilmeli.", nameof(forexBuying));

        return new ExchangeRate
        {
            Currency = code,
            RateDate = rateDate,
            Unit = unit,
            ForexBuying = forexBuying,
            ForexSelling = forexSelling,
            BanknoteBuying = banknoteBuying,
            BanknoteSelling = banknoteSelling,
            Source = string.IsNullOrWhiteSpace(source) ? SourceTcmb : source.Trim().ToLowerInvariant(),
            BulletinNo = bulletinNo?.Trim(),
        };
    }

    /// <summary>Aynı güne yeni bülten gelirse üzerine yazılır.</summary>
    public void Update(
        decimal? forexBuying, decimal? forexSelling, decimal? banknoteBuying,
        decimal? banknoteSelling, int unit, string source, string? bulletinNo)
    {
        ForexBuying = forexBuying;
        ForexSelling = forexSelling;
        BanknoteBuying = banknoteBuying;
        BanknoteSelling = banknoteSelling;
        Unit = unit <= 0 ? 1 : unit;
        Source = string.IsNullOrWhiteSpace(source) ? Source : source.Trim().ToLowerInvariant();
        BulletinNo = bulletinNo?.Trim() ?? BulletinNo;
    }

    /// <summary>
    /// İstenen türdeki kuru <b>tek birim</b> için döndürür.
    ///
    /// <para>TCMB kimi para birimi için efektif kur yayımlamaz (ör. SDR). O durumda
    /// döviz kuruna düşülür; kur bulunamadı diye işlemi durdurmak yerine mevzuatın da
    /// kabul ettiği en yakın kur kullanılır.</para>
    /// </summary>
    public decimal? PerUnit(RateKind kind = RateKind.ForexBuying)
    {
        var value = kind switch
        {
            RateKind.ForexBuying => ForexBuying ?? BanknoteBuying,
            RateKind.ForexSelling => ForexSelling ?? BanknoteSelling,
            RateKind.BanknoteBuying => BanknoteBuying ?? ForexBuying,
            RateKind.BanknoteSelling => BanknoteSelling ?? ForexSelling,
            _ => ForexBuying,
        };

        return value is { } rate && rate > 0 ? rate / Unit : null;
    }

    public static string Normalize(string currency) => currency.Trim().ToUpperInvariant();

    public static bool IsBase(string? currency) =>
        string.IsNullOrWhiteSpace(currency) || Normalize(currency) == BaseCurrency;

    public static string Label(RateKind kind) => kind switch
    {
        RateKind.ForexBuying => "Döviz alış",
        RateKind.ForexSelling => "Döviz satış",
        RateKind.BanknoteBuying => "Efektif alış",
        RateKind.BanknoteSelling => "Efektif satış",
        _ => kind.ToString(),
    };
}
