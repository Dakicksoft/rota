using System.Linq.Expressions;
using System.Reflection;
using Rota.Application.Common.Reporting;

namespace Rota.Infrastructure.Reporting;

/// <summary>
/// Zaman kırılımı ifadeleri.
///
/// <para><b>Neden <c>date_trunc</c> kullanılmıyor:</b> bu sürücü sürümü onu LINQ'e açmıyor.
/// Yerine her sağlayıcının çevirdiği yapılar kullanılıyor: <c>.Date</c> ve
/// <c>new DateTime(yıl, ay, gün)</c>. Haftalık kırılım bu yolla üretilemediği için günlük
/// sonuçtan katlanıyor (bkz. <see cref="ReportMeasureDef.IsFoldable"/>).</para>
///
/// <para><b>Sapma neden ekleniyor:</b> tarihler UTC saklanıyor. Sapma eklenmeden "gün"
/// kutusu UTC gününe göre oluşur ve İstanbul'da gece 01:00'de yapılan teslim bir önceki
/// güne düşerdi. Sabit sapma kullanılıyor — Türkiye'de yaz saati uygulaması yok; yaz saati
/// olan dilimlerde geçiş gününde bir saatlik kayma kalır.</para>
/// </summary>
internal static class ReportBucketExpressions
{
    public static LambdaExpression Build(ReportDimensionDef dateField, string bucket, TimeSpan offset)
    {
        var hours = offset.TotalHours;

        Expression<Func<DateTime?, DateTime?>> truncate = bucket switch
        {
            ReportBuckets.Month => d => new DateTime(
                d!.Value.AddHours(hours).Year, d.Value.AddHours(hours).Month, 1),

            ReportBuckets.Quarter => d => new DateTime(
                d!.Value.AddHours(hours).Year, ((d.Value.AddHours(hours).Month - 1) / 3 * 3) + 1, 1),

            ReportBuckets.Year => d => new DateTime(d!.Value.AddHours(hours).Year, 1, 1),

            _ => d => d!.Value.AddHours(hours).Date,
        };

        return truncate;
    }

    /// <summary>Kırılımı satır parametresine bağlar.</summary>
    public static LambdaExpression Build<TRow>(ReportDimensionDef dateField, string bucket, TimeSpan offset)
    {
        var parameter = Expression.Parameter(typeof(TRow), "row");
        var date = ReportQueryRunner.Rebind(dateField.Selector, parameter);
        var body = ReportQueryRunner.Rebind(Build(dateField, bucket, offset), date);

        return Expression.Lambda<Func<TRow, DateTime?>>(body, parameter);
    }
}

/// <summary>
/// Toplama çağrılarını kurar.
///
/// <para>Çağrılar <c>Enumerable</c> üzerinden kuruluyor çünkü <c>GroupBy(...).Select(g =&gt; ...)</c>
/// içinde <c>g</c> bir <see cref="IGrouping{TKey,TElement}"/>; derleyicinin ürettiği ağaç da
/// tam olarak budur ve EF bu biçimi tanıyıp SQL toplama fonksiyonuna çevirir.</para>
/// </summary>
internal static class ReportAggregates
{
    public static Expression Build<TRow>(ReportMeasureDef measure, ParameterExpression group)
    {
        if (measure.Aggregate == ReportAggregate.Count)
            return ToDecimal(Expression.Call(CountMethod.MakeGenericMethod(typeof(TRow)), group));

        if (measure.Selector is null)
            return Expression.Constant(null, typeof(decimal?));

        if (measure.Aggregate == ReportAggregate.CountDistinct)
        {
            var keyType = measure.Selector.ReturnType;

            var selected = Expression.Call(
                SelectMethod.MakeGenericMethod(typeof(TRow), keyType), group, measure.Selector);
            var distinct = Expression.Call(DistinctMethod.MakeGenericMethod(keyType), selected);

            return ToDecimal(Expression.Call(CountMethod.MakeGenericMethod(keyType), distinct));
        }

        var method = measure.Aggregate switch
        {
            ReportAggregate.Average => AverageMethod,
            ReportAggregate.Min => MinMethod,
            ReportAggregate.Max => MaxMethod,
            _ => SumMethod,
        };

        return Expression.Call(method.MakeGenericMethod(typeof(TRow)), group, measure.Selector);
    }

    private static Expression ToDecimal(Expression count) =>
        Expression.Convert(Expression.Convert(count, typeof(decimal)), typeof(decimal?));

    private static readonly MethodInfo CountMethod = typeof(Enumerable).GetMethods()
        .First(m => m.Name == nameof(Enumerable.Count) && m.GetParameters().Length == 1);

    private static readonly MethodInfo DistinctMethod = typeof(Enumerable).GetMethods()
        .First(m => m.Name == nameof(Enumerable.Distinct) && m.GetParameters().Length == 1);

    private static readonly MethodInfo SelectMethod = typeof(Enumerable).GetMethods()
        .First(m => m.Name == nameof(Enumerable.Select)
                    && m.GetParameters().Length == 2
                    && m.GetParameters()[1].ParameterType.GetGenericArguments().Length == 2);

    private static readonly MethodInfo SumMethod = Numeric(nameof(Enumerable.Sum));
    private static readonly MethodInfo AverageMethod = Numeric(nameof(Enumerable.Average));
    private static readonly MethodInfo MinMethod = Numeric(nameof(Enumerable.Min));
    private static readonly MethodInfo MaxMethod = Numeric(nameof(Enumerable.Max));

    /// <summary><c>decimal?</c> seçici alan tek jenerik parametreli aşırı yükü bulur.</summary>
    private static MethodInfo Numeric(string name) => typeof(Enumerable).GetMethods()
        .First(m => m.Name == name
                    && m.GetGenericArguments().Length == 1
                    && m.GetParameters().Length == 2
                    && m.GetParameters()[1].ParameterType.IsGenericType
                    && m.GetParameters()[1].ParameterType.GetGenericArguments().Length == 2
                    && m.GetParameters()[1].ParameterType.GetGenericArguments()[1] == typeof(decimal?));
}
