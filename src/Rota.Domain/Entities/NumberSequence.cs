using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Belge numarası sayacı.
///
/// <para><b>Neden gerekli:</b> numaralar <c>Count + 1</c> ile üretiliyordu. Bu desenin üç
/// ayrı kusuru var:</para>
///
/// <list type="number">
///   <item>İki eşzamanlı belge aynı sayıyı okur ve <b>aynı numarayı alır</b>. Mükerrer
///         yevmiye numarası denetimde ciddi bir bulgudur.</item>
///   <item>Bir belge silinince sayaç geri gider; bir sonraki belge <b>kullanılmış bir
///         numarayı</b> yeniden üretir. Numarası olan belge silinmemeli, ama sistem buna
///         güvenemez.</item>
///   <item>Silinen satır tekil indeksi işgal ediyorsa numara üretimi kalıcı olarak
///         çakışır ve belge hiç kesilemez.</item>
/// </list>
///
/// <para>Sayaç ayrı bir satırda tutulunca numara <b>hiç geri gitmez</b>: silinen belgenin
/// numarası boşta kalır, yeniden kullanılmaz. Eşzamanlılık ise iyimser kilitle çözülür —
/// artırma yan etkisi olmayan saf bir işlem olduğu için çakışmada yeniden denemek
/// güvenlidir.</para>
/// </summary>
public sealed class NumberSequence : BaseAuditableEntity, ICompanyScoped, IVersioned
{
    public Guid CompanyId { get; set; }

    /// <summary>Sürüm — iyimser kilit; iki eşzamanlı artırmadan biri yeniden dener.</summary>
    public int Version { get; set; }

    /// <summary>Belge türü (<see cref="NumberSequenceKinds"/>).</summary>
    public string Kind { get; private set; } = null!;

    /// <summary>Sayacın yılı; yıldan bağımsız sayaçlarda 0.</summary>
    public int Year { get; private set; }

    /// <summary>Son verilen sıra numarası. Sıfırdan başlar, hiç geri gitmez.</summary>
    public long LastValue { get; private set; }

    private NumberSequence() { }

    public static NumberSequence Create(string kind, int year, long startFrom = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentOutOfRangeException.ThrowIfNegative(startFrom);

        return new NumberSequence
        {
            Kind = kind.Trim().ToLowerInvariant(),
            Year = year,
            LastValue = startFrom,
        };
    }

    /// <summary>Sayacı bir artırır ve yeni değeri döndürür.</summary>
    public long Next() => ++LastValue;

    /// <summary>
    /// Sayacı en az verilen değere taşır. Mevcut belgelerden devralınırken kullanılır;
    /// sayacı asla geriye almaz.
    /// </summary>
    public void EnsureAtLeast(long value)
    {
        if (value > LastValue) LastValue = value;
    }
}

/// <summary>Sayaç türleri. Numara biçimi <c>DocumentNumbers</c> içinde tanımlı.</summary>
public static class NumberSequenceKinds
{
    public const string Journal = "journal";
    public const string Invoice = "invoice";
    public const string FixedAsset = "fixed-asset";
    public const string CarrierSettlement = "carrier-settlement";
    public const string CashAdvance = "cash-advance";
    public const string ExpenseClaim = "expense-claim";
    public const string DespatchAdvice = "despatch-advice";
    public const string Contract = "contract";
    public const string Quotation = "quotation";
    public const string Employee = "employee";
    public const string PurchaseOrder = "purchase-order";
    public const string GoodsReceipt = "goods-receipt";
}
