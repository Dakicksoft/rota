namespace Rota.Application.Common.Reporting;

/// <summary>
/// Doğrulanmış sorgu tarifi — doğal dil sorusunun makine tarafında karşılığı.
///
/// <para><b>Neden SQL değil:</b> modelin ham SQL yazması bu kod tabanında üç kuralı birden
/// kırardı. Kiracı ayrımı EF global query filter'a bağlı ve ham SQL onu atlar; iş kaynakları
/// arasında yabancı anahtar olmadığı için model join'leri uydurur; para kuruş, miktar binde ve
/// tarihler UTC olduğundan sonuçlar sessizce yanlış ölçekte çıkar. Tarif yaklaşımında model
/// yalnızca <b>hangi</b> veri kümesinden <b>neyi</b> istediğini söyler; nasıl sorgulanacağına
/// <see cref="Rota.Application.Common.Interfaces.IReportEngine"/> karar verir.</para>
/// </summary>
/// <param name="Dataset">Veri kümesi anahtarı (ör. <c>deliveries</c>). Katalogda yoksa sorgu reddedilir.</param>
/// <param name="Filters">Süzgeçler — yalnızca kümenin tanımlı boyutları üzerinde.</param>
/// <param name="DateField">Tarih aralığının uygulanacağı alan. Boşsa kümenin varsayılanı kullanılır.</param>
/// <param name="Range">Göreli aralık belirteci (<see cref="ReportRanges"/>). Sabit tarih yerine
/// göreli tutulur: panele sabitlenen kart bir hafta sonra da "bu hafta"yı göstermeli.</param>
/// <param name="From">Özel aralığın başı (<see cref="Range"/> = <c>custom</c> ise).</param>
/// <param name="To">Özel aralığın sonu — dahil.</param>
/// <param name="Bucket">Zaman kırılımı (<c>day</c>, <c>week</c>, <c>month</c>, <c>quarter</c>, <c>year</c>).
/// <c>none</c> ise zaman ekseni oluşmaz.</param>
/// <param name="GroupBy">Kategorik kırılımlar — en fazla iki tane.</param>
/// <param name="Measures">Ölçüler — en fazla dört tane. Boşsa kümenin varsayılan ölçüsü kullanılır.</param>
/// <param name="SortBy">Sıralama anahtarı: bir ölçü ya da boyut anahtarı.</param>
/// <param name="Desc">Azalan sıralama.</param>
/// <param name="Limit">Satır üst sınırı.</param>
/// <param name="Chart">Önerilen görselleştirme (<see cref="ReportCharts"/>).</param>
public sealed record ReportSpec(
    string Dataset,
    IReadOnlyList<ReportFilter>? Filters = null,
    string? DateField = null,
    string? Range = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Bucket = null,
    IReadOnlyList<string>? GroupBy = null,
    IReadOnlyList<string>? Measures = null,
    string? SortBy = null,
    bool Desc = true,
    int? Limit = null,
    string? Chart = null)
{
    /// <summary>Kırılımsız, tek satırlık sonuç mu? (ör. "bu hafta kaç araç" → tek sayı)</summary>
    public bool IsScalar =>
        (GroupBy is null || GroupBy.Count == 0) && !ReportBuckets.IsTimeBucket(Bucket);
}

/// <summary>Tek bir süzgeç koşulu.</summary>
/// <param name="Field">Boyut anahtarı. Kümede tanımlı değilse sorgu reddedilir.</param>
/// <param name="Op">Operatör — <see cref="ReportOperators"/>.</param>
/// <param name="Value">Tek değerli operatörler için değer.</param>
/// <param name="Values">Çok değerli operatörler (<c>in</c>) için değerler.</param>
public sealed record ReportFilter(
    string Field, string Op, string? Value = null, IReadOnlyList<string>? Values = null);

/// <summary>Desteklenen süzgeç operatörleri. Katalog dışı bir operatör sorguyu düşürür.</summary>
public static class ReportOperators
{
    public const string Equal = "eq";
    public const string NotEquals = "ne";
    public const string Contains = "contains";
    public const string In = "in";
    public const string GreaterThan = "gt";
    public const string GreaterOrEqual = "gte";
    public const string LessThan = "lt";
    public const string LessOrEqual = "lte";
    public const string IsNull = "isnull";
    public const string NotNull = "notnull";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Equal, NotEquals, Contains, In, GreaterThan, GreaterOrEqual, LessThan, LessOrEqual, IsNull, NotNull,
    };

    public static bool IsKnown(string? op) => op is not null && All.Contains(op);
}

/// <summary>
/// Göreli tarih aralıkları.
///
/// <para>Aralık <b>şirketin saat diliminde</b> çözülür, sunucununkinde değil — "bugün"
/// İstanbul'da gece yarısı başlar, konteynerin UTC gece yarısında değil.</para>
/// </summary>
public static class ReportRanges
{
    public const string Today = "today";
    public const string Yesterday = "yesterday";
    public const string ThisWeek = "thisWeek";
    public const string LastWeek = "lastWeek";
    public const string ThisMonth = "thisMonth";
    public const string LastMonth = "lastMonth";
    public const string ThisQuarter = "thisQuarter";
    public const string ThisYear = "thisYear";
    public const string LastYear = "lastYear";
    public const string Last7Days = "last7d";
    public const string Last30Days = "last30d";
    public const string Last90Days = "last90d";
    public const string Last12Months = "last12m";
    public const string AllTime = "allTime";
    public const string Custom = "custom";

    /// <summary>Kullanıcıya gösterilecek Türkçe etiket.</summary>
    public static string Label(string? range) => range switch
    {
        Today => "bugün",
        Yesterday => "dün",
        ThisWeek => "bu hafta",
        LastWeek => "geçen hafta",
        ThisMonth => "bu ay",
        LastMonth => "geçen ay",
        ThisQuarter => "bu çeyrek",
        ThisYear => "bu yıl",
        LastYear => "geçen yıl",
        Last7Days => "son 7 gün",
        Last30Days => "son 30 gün",
        Last90Days => "son 90 gün",
        Last12Months => "son 12 ay",
        Custom => "seçilen aralık",
        _ => "tüm zamanlar",
    };
}

/// <summary>Zaman kırılımı belirteçleri.</summary>
public static class ReportBuckets
{
    public const string None = "none";
    public const string Day = "day";
    public const string Week = "week";
    public const string Month = "month";
    public const string Quarter = "quarter";
    public const string Year = "year";

    public static bool IsTimeBucket(string? bucket) =>
        bucket is Day or Week or Month or Quarter or Year;

    /// <summary>Postgres <c>date_trunc</c> alan adı. Bilinmeyen değer <c>day</c>'e düşer.</summary>
    public static string TruncField(string? bucket) => bucket switch
    {
        Week => "week",
        Month => "month",
        Quarter => "quarter",
        Year => "year",
        _ => "day",
    };

    public static string Label(string? bucket) => bucket switch
    {
        Week => "Hafta",
        Month => "Ay",
        Quarter => "Çeyrek",
        Year => "Yıl",
        _ => "Gün",
    };
}

/// <summary>Görselleştirme türleri — istemcideki MudChart karşılıkları.</summary>
public static class ReportCharts
{
    public const string Table = "table";
    public const string Bar = "bar";
    public const string Line = "line";
    public const string Pie = "pie";
    public const string Donut = "donut";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Table, Bar, Line, Pie, Donut,
    };

    public static string Normalize(string? chart) =>
        chart is not null && All.Contains(chart) ? chart.ToLowerInvariant() : Table;
}
