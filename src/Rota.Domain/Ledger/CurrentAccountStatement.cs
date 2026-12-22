using Rota.Domain.Entities;

namespace Rota.Domain.Ledger;

/// <summary>Ekstresi çıkarılan tarafın cari niteliği.</summary>
public enum PartyKind
{
    /// <summary>Müşteri — 120 Alıcılar, borç bakiye verir (bize borçlu).</summary>
    Customer = 0,

    /// <summary>Tedarikçi/taşıyıcı — 320 Satıcılar, alacak bakiye verir (biz borçluyuz).</summary>
    Vendor = 1,
}

/// <summary>Ekstredeki hareketin kaynağı.</summary>
public enum StatementMovementKind
{
    Invoice = 0,
    InvoicePayment = 1,
    Settlement = 2,
    SettlementPayment = 3,
    Adjustment = 4,

    /// <summary>Başka programdan taşınan açılış bakiyesi.</summary>
    Opening = 5,
}

/// <summary>
/// Ekstreye giren tek hareket. Borç ve alacak ayrı sütunlardır; muhasebede bir hareket
/// ikisinden yalnızca birine yazılır.
///
/// <para><b>Tutarlar daima yerel para biriminde.</b> Cari bakiye tek bir toplamdır; farklı
/// kurlardaki tutarları çevirmeden toplamak, 12.500 doları 12.500 lira sayıp borcu gerçeğin
/// çok altında göstermek demekti. Belgenin kendi tutarı <see cref="OriginalAmount"/> ve
/// <see cref="OriginalCurrency"/> ile ayrıca taşınıyor: ekstre hem toplamı doğru versin hem
/// müşteri kendi faturasını tanıyabilsin.</para>
/// </summary>
/// <param name="Debit">Yerel para biriminde borç.</param>
/// <param name="Credit">Yerel para biriminde alacak.</param>
/// <param name="OriginalCurrency">Belgenin kendi para birimi; yerelse null.</param>
/// <param name="OriginalAmount">Belgenin kendi tutarı (çevrilmemiş).</param>
/// <param name="Rate">Çevrimde kullanılan kur.</param>
public sealed record StatementMovement(
    DateOnly Date, StatementMovementKind Kind, string DocumentNo, string Description,
    long Debit, long Credit, Guid? SourceId = null, string? SourceType = null,
    string? OriginalCurrency = null, long OriginalAmount = 0, decimal Rate = 1m)
{
    /// <summary>Belge yabancı para cinsinden mi — ekstrede özgün tutar da gösterilir.</summary>
    public bool IsForeignCurrency => !ExchangeRate.IsBase(OriginalCurrency);
}

/// <summary>Yürüyen bakiyesi hesaplanmış ekstre satırı.</summary>
public sealed record StatementLine(StatementMovement Movement, long RunningBalance)
{
    public DateOnly Date => Movement.Date;
    public string DocumentNo => Movement.DocumentNo;
    public string Description => Movement.Description;
    public long Debit => Movement.Debit;
    public long Credit => Movement.Credit;
}

/// <summary>
/// Cari hesap ekstresi.
///
/// <para><b>Bakiye işareti muhasebe kuralıdır, tercih değil:</b> bakiye
/// <c>açılış + Σborç − Σalacak</c> ile hesaplanır. Müşteride pozitif bakiye "bize borçlu",
/// tedarikçide negatif bakiye "biz borçluyuz" demektir. İşareti taraf tipine göre
/// çevirmek ekstreyi muhasebe defteriyle uyumsuz hâle getirirdi.</para>
/// </summary>
public sealed record CurrentAccountStatement(
    Guid PartyId, string PartyName, PartyKind Kind,
    DateOnly From, DateOnly To,
    long OpeningBalance, IReadOnlyList<StatementLine> Lines,
    long TotalDebit, long TotalCredit, long ClosingBalance, string Currency)
{
    /// <summary>Bakiyenin hangi tarafta olduğu — ekstrede yazıyla belirtilir.</summary>
    public string BalanceLabel => ClosingBalance switch
    {
        > 0 => "Borç",
        < 0 => "Alacak",
        _ => "Kapalı",
    };

    /// <summary>İşaretsiz bakiye — ekstrede tutar sütununda böyle gösterilir.</summary>
    public long BalanceAmount => Math.Abs(ClosingBalance);

    public bool IsSettled => ClosingBalance == 0;
}

/// <summary>
/// Ekstre kurgusu — saf, yan-etkisiz.
///
/// <para>Hareketleri veritabanından toplamak uygulama katmanının işi; bu sınıf yalnızca
/// sıralama, açılış bakiyesi ve yürüyen bakiye hesabını yapar. Aynı kural hem ekran hem
/// PDF çıktısı için geçerli olmalı, iki yerde iki farklı toplam çıkmamalı.</para>
/// </summary>
public static class CurrentAccountStatementBuilder
{
    /// <summary>
    /// Verilen dönemin ekstresini kurar.
    /// </summary>
    /// <param name="openingBalance">Dönem başındaki bakiye (önceki hareketlerin toplamı).</param>
    /// <param name="movements">Dönem içindeki hareketler; sıralı olmak zorunda değil.</param>
    public static CurrentAccountStatement Build(
        Guid partyId, string partyName, PartyKind kind,
        DateOnly from, DateOnly to, long openingBalance,
        IEnumerable<StatementMovement> movements, string currency = "TRY")
    {
        var ordered = movements
            .Where(m => m.Date >= from && m.Date <= to)
            // Aynı gün içinde önce borç, sonra alacak: fatura kesildiği gün tahsil
            // edilirse ekstre "önce borçlandı, sonra kapandı" sırasıyla okunmalı.
            .OrderBy(m => m.Date)
            .ThenByDescending(m => m.Debit)
            .ThenBy(m => m.DocumentNo, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var lines = new List<StatementLine>(ordered.Count);
        var balance = openingBalance;

        foreach (var movement in ordered)
        {
            balance += movement.Debit - movement.Credit;
            lines.Add(new StatementLine(movement, balance));
        }

        return new CurrentAccountStatement(
            partyId, partyName, kind, from, to, openingBalance, lines,
            ordered.Sum(m => m.Debit), ordered.Sum(m => m.Credit), balance, currency);
    }

    /// <summary>
    /// Dönem öncesi hareketlerden açılış bakiyesini hesaplar. Ekstre yalnızca dönem
    /// hareketlerini gösterse bile bakiyenin doğru başlaması için bu gerekir.
    /// </summary>
    public static long OpeningBalanceFrom(IEnumerable<StatementMovement> allMovements, DateOnly from) =>
        allMovements.Where(m => m.Date < from).Sum(m => m.Debit - m.Credit);

    public static string Label(StatementMovementKind kind) => kind switch
    {
        StatementMovementKind.Invoice => "Fatura",
        StatementMovementKind.InvoicePayment => "Tahsilat",
        StatementMovementKind.Settlement => "Hakediş",
        StatementMovementKind.SettlementPayment => "Ödeme",
        StatementMovementKind.Opening => "Devir",
        _ => "Düzeltme",
    };
}
