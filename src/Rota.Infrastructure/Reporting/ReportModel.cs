using System.Linq.Expressions;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;

namespace Rota.Infrastructure.Reporting;

/// <summary>Ölçünün nasıl toplanacağı.</summary>
internal enum ReportAggregate
{
    /// <summary>Satır sayısı.</summary>
    Count = 0,

    /// <summary>Tekil değer sayısı — "kaç araç", "kaç müşteri" sorularının karşılığı.</summary>
    CountDistinct = 1,

    Sum = 2,
    Average = 3,
    Min = 4,
    Max = 5,
}

/// <summary>
/// Boyut — süzülebilen ve kırılım yapılabilen alan.
///
/// <para><see cref="Selector"/> tipi <see cref="Kind"/>'a bağlıdır: metin boyutlarda
/// <c>Func&lt;TRow,string?&gt;</c>, tarih boyutlarda <c>Func&lt;TRow,DateTime?&gt;</c>,
/// diğerlerinde <c>Func&lt;TRow,decimal?&gt;</c>. Tek bir <see cref="LambdaExpression"/>
/// alanında tutulmalarının sebebi, kümelerin tek listede tanımlanabilmesi.</para>
/// </summary>
/// <param name="IsCountry">Ülke alanı mı? Öyleyse süzgeç değeri eş adlarıyla genişletilir —
/// "İngiltere" yazan yönetici, veritabanında "United Kingdom" duran kaydı da bulmalı.</param>
internal sealed record ReportDimensionDef(
    string Key,
    string Label,
    ReportValueKind Kind,
    LambdaExpression Selector,
    string? Hint = null,
    bool IsCountry = false,
    IReadOnlyList<string>? Values = null,
    Func<string?, string?>? Display = null)
{
    public bool IsDate => Kind == ReportValueKind.Date;
    public bool IsText => Kind == ReportValueKind.Text;

    public ReportFieldInfo ToInfo() => new(Key, Label, Kind, Hint, Values);
}

/// <summary>
/// Ölçü — toplanan sayı.
///
/// <para><see cref="Selector"/>, <see cref="ReportAggregate.Count"/> dışındaki toplamalarda
/// zorunludur: sayısal toplamalarda <c>Func&lt;TRow,decimal?&gt;</c>, tekil sayımda
/// <c>Func&lt;TRow,Guid?&gt;</c> ya da <c>Func&lt;TRow,string?&gt;</c>.</para>
/// </summary>
internal sealed record ReportMeasureDef(
    string Key,
    string Label,
    ReportValueKind Kind,
    ReportAggregate Aggregate,
    LambdaExpression? Selector = null,
    string? Hint = null)
{
    /// <summary>
    /// Gün kırılımından hafta kırılımına toplanabilir mi?
    ///
    /// <para>Postgres'in <c>date_trunc</c>'ı bu sürücüde LINQ'e açık olmadığından haftalık
    /// kırılım günlük sonuçların katlanmasıyla üretiliyor. Sayım ve toplam katlanabilir
    /// (günlük sayıların toplamı haftalık sayıdır); ortalama ve tekil sayım katlanamaz —
    /// aynı aracın iki gün çalışması haftada iki araç etmez.</para>
    /// </summary>
    public bool IsFoldable => Aggregate is ReportAggregate.Count or ReportAggregate.Sum
        or ReportAggregate.Min or ReportAggregate.Max;

    public ReportFieldInfo ToInfo() => new(Key, Label, Kind, Hint);
}

/// <summary>Kümenin çalıştırılması için gereken bağlam.</summary>
/// <param name="From">Aralık başı — şirket saatinden UTC'ye çevrilmiş, dahil.</param>
/// <param name="To">Aralık sonu — UTC, hariç (yarı açık aralık; gün sonunu kaçırmamak için).</param>
/// <param name="TimeZoneOffset">Gün kırılımını şirket gününe hizalamak için kullanılan sapma.</param>
internal sealed record ReportRunContext(
    IApplicationDbContext Db,
    DateTime? From,
    DateTime? To,
    TimeSpan TimeZoneOffset,
    int Limit);

/// <summary>Tip bağımsız küme yüzü — katalog bunları bir listede tutar.</summary>
internal abstract class ReportDatasetBase
{
    public abstract string Key { get; }
    public abstract string Label { get; }
    public abstract string Description { get; }
    public abstract string RequiredPermission { get; }
    public abstract IReadOnlyList<ReportDimensionDef> Dimensions { get; }
    public abstract IReadOnlyList<ReportMeasureDef> Measures { get; }
    public abstract string? DefaultDateField { get; }
    public abstract string? DefaultMeasure { get; }

    public ReportDimensionDef? FindDimension(string? key) =>
        key is null ? null : Dimensions.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));

    public ReportMeasureDef? FindMeasure(string? key) =>
        key is null ? null : Measures.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));

    public ReportDatasetInfo Describe() => new(
        Key, Label, Description, RequiredPermission,
        Dimensions.Where(d => !d.IsDate).Select(d => d.ToInfo()).ToList(),
        Measures.Select(m => m.ToInfo()).ToList(),
        Dimensions.Where(d => d.IsDate).Select(d => d.ToInfo()).ToList(),
        DefaultDateField, DefaultMeasure);

    public abstract Task<ReportResult> RunAsync(
        ReportSpec spec, ReportRunContext context, CancellationToken cancellationToken);
}

/// <summary>
/// Satır tipi bilinen küme. Kaynak sorgu düz bir DTO'ya yansıtılır; boyut ve ölçüler bu DTO
/// üzerinde tanımlanır.
///
/// <para><b>Neden düz DTO:</b> iş kaynakları arasında yabancı anahtar yok, dolayısıyla
/// gezinme özelliği de yok. Her küme ihtiyacı olan bağları ilişkili alt sorgularla kendi
/// kurar ve sonrasında motor tek bir düz tablo üzerinde çalışır — süzgeç ve kırılım
/// mantığının küme sayısı kadar tekrarlanması böylece gerekmez.</para>
/// </summary>
internal sealed class ReportDataset<TRow>(
    string key,
    string label,
    string description,
    string requiredPermission,
    Func<IApplicationDbContext, IQueryable<TRow>> source,
    IReadOnlyList<ReportDimensionDef> dimensions,
    IReadOnlyList<ReportMeasureDef> measures,
    string? defaultDateField = null,
    string? defaultMeasure = null) : ReportDatasetBase
{
    public override string Key => key;
    public override string Label => label;
    public override string Description => description;
    public override string RequiredPermission => requiredPermission;
    public override IReadOnlyList<ReportDimensionDef> Dimensions => dimensions;
    public override IReadOnlyList<ReportMeasureDef> Measures => measures;
    public override string? DefaultDateField => defaultDateField;
    public override string? DefaultMeasure => defaultMeasure;

    public override Task<ReportResult> RunAsync(
        ReportSpec spec, ReportRunContext context, CancellationToken cancellationToken) =>
        ReportQueryRunner.RunAsync(this, source(context.Db), spec, context, cancellationToken);
}

/// <summary>Küme tanımlarını okunur kılan kısa yollar.</summary>
internal static class Dim
{
    public static ReportDimensionDef Text<TRow>(
        string key, string label, Expression<Func<TRow, string?>> selector, string? hint = null) =>
        new(key, label, ReportValueKind.Text, selector, hint);

    /// <summary>
    /// Ülke alanı. Veritabanında ISO 3166-1 alpha-2 kodu duruyor: süzgeç değeri eş adlarıyla
    /// genişletiliyor (yönetici "İngiltere" yazıyor, kayıt <c>GB</c> tutuyor) ve kırılım
    /// sonucu Türkçe adına çevriliyor (eksende <c>GB</c> değil "İngiltere" yazsın).
    /// </summary>
    public static ReportDimensionDef Country<TRow>(
        string key, string label, Expression<Func<TRow, string?>> selector, string? hint = null) =>
        new(key, label, ReportValueKind.Text, selector,
            hint ?? "İki harfli ülke kodu saklanır; ülke adıyla da süzebilirsiniz.",
            IsCountry: true, Display: CountryAliases.Label);

    public static ReportDimensionDef Date<TRow>(
        string key, string label, Expression<Func<TRow, DateTime?>> selector, string? hint = null) =>
        new(key, label, ReportValueKind.Date, selector, hint);

    /// <summary>
    /// Sayısal alan — yalnızca süzgeçte kullanılır.
    ///
    /// <para>Kırılım için açılmıyor: sürekli bir sayıyı gruplamak her değer için bir satır
    /// üretir ve okunur bir tablo çıkmaz. Aralık sormak isteyen süzgeç kullanır.</para>
    /// </summary>
    public static ReportDimensionDef Number<TRow>(
        string key, string label, Expression<Func<TRow, decimal?>> selector,
        ReportValueKind kind = ReportValueKind.Number, string? hint = null) =>
        new(key, label, kind, selector, hint ?? "Yalnızca süzgeçte kullanılır.");

    /// <summary>
    /// Sabit değerli metin boyutu — yansıtmada koşulla üretilen etiketler
    /// ("Atanmış"/"Atanmamış" gibi). Değerler listelenir ki süzgeçte tahmin gerekmesin.
    /// </summary>
    public static ReportDimensionDef Flag<TRow>(
        string key, string label, Expression<Func<TRow, string?>> selector,
        string[] values, string? hint = null) =>
        new(key, label, ReportValueKind.Text, selector, hint, Values: values);

    /// <summary>
    /// Enum boyutu — Türkçe etiketi <b>veritabanında</b> üretir.
    ///
    /// <para><c>ToString()</c> kullanılmıyor: enum'lar dizeye çevrilerek saklanıyor ve
    /// sağlayıcının bu çağrıyı çevirebildiği garanti değil. Bunun yerine etiketler bir
    /// <c>CASE</c> ifadesine açılıyor; hem çeviri garanti oluyor hem de kırılım doğrudan
    /// okunabilir etiketle geliyor — grafik ekseninde "Overdue" değil "Vadesi geçti" yazıyor.</para>
    /// </summary>
    public static ReportDimensionDef Enum<TRow, TEnum>(
        string key, string label, Expression<Func<TRow, TEnum>> selector,
        Func<TEnum, string> naming, string? hint = null)
        where TEnum : struct, Enum
    {
        var body = System.Enum.GetValues<TEnum>().Aggregate(
            (Expression)Expression.Constant(null, typeof(string)),
            (rest, value) => Expression.Condition(
                Expression.Equal(selector.Body, Expression.Constant(value, typeof(TEnum))),
                Expression.Constant(naming(value), typeof(string)),
                rest));

        return new ReportDimensionDef(
            key, label, ReportValueKind.Text,
            Expression.Lambda<Func<TRow, string?>>(body, selector.Parameters), hint,
            Values: System.Enum.GetValues<TEnum>().Select(naming).Distinct().ToList());
    }

    /// <summary>Boş bırakılabilen enum boyutu.</summary>
    public static ReportDimensionDef Enum<TRow, TEnum>(
        string key, string label, Expression<Func<TRow, TEnum?>> selector,
        Func<TEnum, string> naming, string? empty = "Belirtilmemiş", string? hint = null)
        where TEnum : struct, Enum
    {
        var body = System.Enum.GetValues<TEnum>().Aggregate(
            (Expression)Expression.Constant(empty, typeof(string)),
            (rest, value) => Expression.Condition(
                Expression.Equal(selector.Body, Expression.Constant(value, typeof(TEnum?))),
                Expression.Constant(naming(value), typeof(string)),
                rest));

        return new ReportDimensionDef(
            key, label, ReportValueKind.Text,
            Expression.Lambda<Func<TRow, string?>>(body, selector.Parameters), hint,
            Values: System.Enum.GetValues<TEnum>().Select(naming)
                .Concat(empty is null ? [] : new[] { empty }).Distinct().ToList());
    }

    /// <summary>
    /// Serbest metin durum alanı — bilinen kodlar Türkçe etikete çevrilir.
    ///
    /// <para>Tanınmayan kod olduğu gibi kalır: uydurma bir çeviri, yanlış bir çeviridir.</para>
    /// </summary>
    public static ReportDimensionDef Lookup<TRow>(
        string key, string label, Expression<Func<TRow, string?>> selector,
        IReadOnlyDictionary<string, string> labels, string? hint = null)
    {
        var body = labels.Aggregate(
            (Expression)selector.Body,
            (rest, pair) => Expression.Condition(
                Expression.Equal(selector.Body, Expression.Constant(pair.Key, typeof(string))),
                Expression.Constant(pair.Value, typeof(string)),
                rest));

        return new ReportDimensionDef(
            key, label, ReportValueKind.Text,
            Expression.Lambda<Func<TRow, string?>>(body, selector.Parameters), hint,
            Values: labels.Values.Distinct().ToList());
    }
}

/// <summary>Ölçü tanımlarını okunur kılan kısa yollar.</summary>
internal static class Measure
{
    public static ReportMeasureDef Count(string key, string label, string? hint = null) =>
        new(key, label, ReportValueKind.Number, ReportAggregate.Count, null, hint);

    public static ReportMeasureDef Distinct<TRow, TKey>(
        string key, string label, Expression<Func<TRow, TKey>> selector, string? hint = null) =>
        new(key, label, ReportValueKind.Number, ReportAggregate.CountDistinct, selector, hint);

    public static ReportMeasureDef Sum<TRow>(
        string key, string label, Expression<Func<TRow, decimal?>> selector,
        ReportValueKind kind = ReportValueKind.Number, string? hint = null) =>
        new(key, label, kind, ReportAggregate.Sum, selector, hint);

    public static ReportMeasureDef Avg<TRow>(
        string key, string label, Expression<Func<TRow, decimal?>> selector,
        ReportValueKind kind = ReportValueKind.Number, string? hint = null) =>
        new(key, label, kind, ReportAggregate.Average, selector, hint);

    public static ReportMeasureDef Max<TRow>(
        string key, string label, Expression<Func<TRow, decimal?>> selector,
        ReportValueKind kind = ReportValueKind.Number, string? hint = null) =>
        new(key, label, kind, ReportAggregate.Max, selector, hint);
}
