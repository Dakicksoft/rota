using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Reporting;

namespace Rota.Infrastructure.Reporting;

/// <summary>
/// Süzgeç koşullarını ifade ağacına çevirir.
///
/// <para><b>Metin karşılaştırması <c>ILIKE</c> ile yapılır:</b> eşleştirme tamamen sunucuda
/// olur, .NET tarafında küçük harfe çevirme yapılmaz. Türkçe'de bu fark önemli — noktalı
/// büyük İ'nin .NET ve PostgreSQL karşılıkları aynı değil ve iki tarafta ayrı ayrı küçültmek
/// "İSTANBUL" ile "İstanbul"u eşleşmez hâle getirebiliyordu.</para>
/// </summary>
internal static class ReportPredicates
{
    public static Expression<Func<TRow, bool>>? Build<TRow>(ReportDimensionDef dimension, ReportFilter filter)
    {
        var op = filter.Op.ToLowerInvariant();

        if (op is ReportOperators.IsNull or ReportOperators.NotNull)
            return NullCheck<TRow>(dimension, op == ReportOperators.IsNull);

        var values = Values(dimension, filter);
        if (values.Count == 0) return null;

        return dimension.Kind switch
        {
            ReportValueKind.Text => TextPredicate<TRow>(dimension, op, values),
            ReportValueKind.Date => DatePredicate<TRow>(dimension, op, values[0]),
            _ => NumberPredicate<TRow>(dimension, op, values[0]),
        };
    }

    /// <summary>Tarih aralığı — alt sınır dahil, üst sınır hariç.</summary>
    public static Expression<Func<TRow, bool>>? DateRange<TRow>(
        ReportDimensionDef dimension, DateTime? from, DateTime? to)
    {
        if (dimension.Kind != ReportValueKind.Date) return null;

        Expression<Func<DateTime?, bool>> test = (from, to) switch
        {
            ({ } f, { } t) => d => d != null && d >= f && d < t,
            ({ } f, null) => d => d != null && d >= f,
            (null, { } t) => d => d != null && d < t,
            _ => d => true,
        };

        return Compose<TRow>(dimension.Selector, test);
    }

    /// <summary>
    /// Süzgeç değerlerini çıkarır; ülke alanlarında eş adları da eklenir.
    ///
    /// <para>Yönetici "İngiltere" yazar, veritabanında adres "United Kingdom" ya da "GB"
    /// olarak durabilir. Eş ad genişletmesi olmadan bu rapor boş dönerdi ve boş bir tablo,
    /// "veri yok" gibi okunurdu.</para>
    /// </summary>
    private static List<string> Values(ReportDimensionDef dimension, ReportFilter filter)
    {
        var raw = filter.Values is { Count: > 0 }
            ? filter.Values.Where(v => !string.IsNullOrWhiteSpace(v)).ToList()
            : string.IsNullOrWhiteSpace(filter.Value) ? [] : [filter.Value];

        if (!dimension.IsCountry || filter.Op is ReportOperators.Contains) return raw;

        return raw.SelectMany(CountryAliases.Expand).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static Expression<Func<TRow, bool>>? NullCheck<TRow>(ReportDimensionDef dimension, bool isNull)
    {
        var parameter = Expression.Parameter(typeof(TRow), "row");
        var value = ReportQueryRunner.Rebind(dimension.Selector, parameter);
        var nullConstant = Expression.Constant(null, value.Type);

        var body = isNull
            ? Expression.Equal(value, nullConstant)
            : Expression.NotEqual(value, nullConstant);

        return Expression.Lambda<Func<TRow, bool>>(body, parameter);
    }

    private static Expression<Func<TRow, bool>>? TextPredicate<TRow>(
        ReportDimensionDef dimension, string op, List<string> values)
    {
        Expression<Func<TRow, bool>>? combined = null;

        foreach (var value in values)
        {
            var pattern = op == ReportOperators.Contains ? $"%{Escape(value)}%" : Escape(value);

            Expression<Func<string?, bool>> test = op switch
            {
                // Null'ı da geçiren "eşit değil": ILIKE null döndürdüğünde satır elenirdi,
                // oysa "sürücüsü Ali olmayan" sorusunun cevabında sürücüsüz kayıtlar da var.
                ReportOperators.NotEquals => s => s == null || !EF.Functions.ILike(s, pattern),
                _ => s => s != null && EF.Functions.ILike(s, pattern),
            };

            var predicate = Compose<TRow>(dimension.Selector, test);
            combined = combined is null ? predicate : Or(combined, predicate, op == ReportOperators.NotEquals);
        }

        return combined;
    }

    private static Expression<Func<TRow, bool>>? DatePredicate<TRow>(
        ReportDimensionDef dimension, string op, string raw)
    {
        if (!TryParseDate(raw, out var value)) return null;
        var next = value.AddDays(1);

        Expression<Func<DateTime?, bool>> test = op switch
        {
            ReportOperators.GreaterThan => d => d != null && d >= next,
            ReportOperators.GreaterOrEqual => d => d != null && d >= value,
            ReportOperators.LessThan => d => d != null && d < value,
            ReportOperators.LessOrEqual => d => d != null && d < next,
            ReportOperators.NotEquals => d => d == null || d < value || d >= next,
            _ => d => d != null && d >= value && d < next,
        };

        return Compose<TRow>(dimension.Selector, test);
    }

    private static Expression<Func<TRow, bool>>? NumberPredicate<TRow>(
        ReportDimensionDef dimension, string op, string raw)
    {
        if (!decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) &&
            !decimal.TryParse(raw, NumberStyles.Any, new CultureInfo("tr-TR"), out value))
            return null;

        Expression<Func<decimal?, bool>> test = op switch
        {
            ReportOperators.GreaterThan => d => d != null && d > value,
            ReportOperators.GreaterOrEqual => d => d != null && d >= value,
            ReportOperators.LessThan => d => d != null && d < value,
            ReportOperators.LessOrEqual => d => d != null && d <= value,
            ReportOperators.NotEquals => d => d == null || d != value,
            _ => d => d != null && d == value,
        };

        return Compose<TRow>(dimension.Selector, test);
    }

    /// <summary>Boyut ifadesini bir test lambdasıyla birleştirip satır yüklemi üretir.</summary>
    private static Expression<Func<TRow, bool>> Compose<TRow>(LambdaExpression selector, LambdaExpression test)
    {
        var parameter = Expression.Parameter(typeof(TRow), "row");
        var value = ReportQueryRunner.Rebind(selector, parameter);
        var body = ReportQueryRunner.Rebind(test, value);
        return Expression.Lambda<Func<TRow, bool>>(body, parameter);
    }

    /// <summary>Çoklu değerleri birleştirir. "Eşit değil" koşulları VE ile bağlanır — biri bile tutmamalı.</summary>
    private static Expression<Func<TRow, bool>> Or<TRow>(
        Expression<Func<TRow, bool>> left, Expression<Func<TRow, bool>> right, bool useAnd)
    {
        var parameter = Expression.Parameter(typeof(TRow), "row");
        var leftBody = ReportQueryRunner.Rebind(left, parameter);
        var rightBody = ReportQueryRunner.Rebind(right, parameter);

        return Expression.Lambda<Func<TRow, bool>>(
            useAnd ? Expression.AndAlso(leftBody, rightBody) : Expression.OrElse(leftBody, rightBody),
            parameter);
    }

    /// <summary>PostgreSQL <c>LIKE</c> joker karakterlerini kaçırır — varsayılan kaçış karakteri ters bölü.</summary>
    private static string Escape(string value) =>
        value.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static bool TryParseDate(string raw, out DateTime value)
    {
        if (DateOnly.TryParse(raw, CultureInfo.InvariantCulture, out var date) ||
            DateOnly.TryParse(raw, new CultureInfo("tr-TR"), out date))
        {
            value = date.ToDateTime(TimeOnly.MinValue);
            return true;
        }

        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            value = parsed.Date;
            return true;
        }

        value = default;
        return false;
    }
}
