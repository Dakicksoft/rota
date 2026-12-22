using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Reporting;

namespace Rota.Infrastructure.Reporting;

/// <summary>Toplama sonucunun sabit taşıyıcısı — kırılım yuvaları ve dört ölçü yuvası.</summary>
internal sealed class ReportAgg
{
    public string? S1 { get; set; }
    public string? S2 { get; set; }
    public DateTime? T { get; set; }
    public decimal? M1 { get; set; }
    public decimal? M2 { get; set; }
    public decimal? M3 { get; set; }
    public decimal? M4 { get; set; }
}

/// <summary>
/// Tarifi çalıştırılabilir bir <see cref="IQueryable{T}"/> zincirine çeviren motor.
///
/// <para><b>Neden ifade ağacı kuruluyor:</b> kırılım ve ölçüler çalışma zamanında belli
/// oluyor, LINQ ise derleme zamanında tiplenmiş. Alternatif her küme için elle yazılmış
/// onlarca sorgu olurdu; bu da "yeni bir soru sorulabilsin" diye kod yazmayı gerektirirdi.
/// Burada kurulan ağaç yine EF'in çevirdiği ağaç — ham SQL üretilmiyor, dolayısıyla kiracı
/// süzgeci ve soft-delete süzgeci yerinde kalıyor.</para>
/// </summary>
internal static class ReportQueryRunner
{
    /// <summary>Tek sorguda dönebilecek en fazla satır — grafik de tablo da bunun ötesinde okunmaz.</summary>
    public const int MaxRows = 500;

    // Gruplama anahtarı olarak anonim tip kullanılıyor: EF'in derleyiciden gördüğü biçim bu.
    // Yuva sayısına göre beş şekil önceden sabitlenmiş; kullanılmayan yuvayı sabit null'la
    // doldurmak "GROUP BY NULL" üretip sağlayıcıya göre farklı davranırdı.
    private static readonly Type KeyS = new { A = default(string) }.GetType();
    private static readonly Type KeySS = new { A = default(string), B = default(string) }.GetType();
    private static readonly Type KeyT = new { T = default(DateTime?) }.GetType();
    private static readonly Type KeyST = new { A = default(string), T = default(DateTime?) }.GetType();
    private static readonly Type KeySST = new { A = default(string), B = default(string), T = default(DateTime?) }.GetType();

    public static async Task<ReportResult> RunAsync<TRow>(
        ReportDatasetBase dataset,
        IQueryable<TRow> source,
        ReportSpec spec,
        ReportRunContext context,
        CancellationToken cancellationToken)
    {
        // ── Alanların çözümü ────────────────────────────────────────────────
        var dateField = dataset.FindDimension(spec.DateField) is { IsDate: true } explicitDate
            ? explicitDate
            : dataset.FindDimension(dataset.DefaultDateField);

        // Yalnızca metin boyutlar kırılım olabilir: tarih ekseni bucket ile kuruluyor,
        // sayısal alanlar ise gruplandığında her değer için ayrı satır üretirdi.
        var categorical = (spec.GroupBy ?? [])
            .Select(dataset.FindDimension)
            .Where(d => d is { IsText: true })
            .Select(d => d!)
            .DistinctBy(d => d.Key)
            .Take(2)
            .ToList();

        var measures = (spec.Measures ?? [])
            .Select(dataset.FindMeasure)
            .Where(m => m is not null)
            .Select(m => m!)
            .DistinctBy(m => m.Key)
            .Take(4)
            .ToList();

        if (measures.Count == 0)
        {
            var fallback = dataset.FindMeasure(dataset.DefaultMeasure) ?? dataset.Measures.FirstOrDefault();
            if (fallback is null) return ReportResult.Failure("Bu veri kümesinde ölçü tanımlı değil.");
            measures.Add(fallback);
        }

        var bucket = ReportBuckets.IsTimeBucket(spec.Bucket) && dateField is not null ? spec.Bucket! : ReportBuckets.None;

        // Haftalık kırılım günlük sonuçların katlanmasıyla üretiliyor (bkz. ReportMeasureDef.IsFoldable).
        // Katlanamayan bir ölçü varsa hafta yerine gün gösterilir ve bu özete yazılır.
        var weekFold = false;
        var weekDowngraded = false;
        if (bucket == ReportBuckets.Week)
        {
            if (measures.All(m => m.IsFoldable)) { weekFold = true; bucket = ReportBuckets.Day; }
            else { weekDowngraded = true; bucket = ReportBuckets.Day; }
        }

        var hasTime = ReportBuckets.IsTimeBucket(bucket);

        // ── Süzgeçler ───────────────────────────────────────────────────────
        var query = source;
        foreach (var filter in spec.Filters ?? [])
        {
            var dimension = dataset.FindDimension(filter.Field);
            if (dimension is null) continue;                       // Bilinmeyen alan sessizce düşer — model uydurmuş olabilir.
            if (!ReportOperators.IsKnown(filter.Op)) continue;

            var predicate = ReportPredicates.Build<TRow>(dimension, filter);
            if (predicate is not null) query = query.Where(predicate);
        }

        // Tarih aralığı yarı açık: gün sonu saat 23:59:59.999'u kaçırmamak için üst sınır hariç.
        if (dateField is not null && (context.From is not null || context.To is not null))
        {
            var range = ReportPredicates.DateRange<TRow>(dateField, context.From, context.To);
            if (range is not null) query = query.Where(range);
        }

        // ── Kırılım ve toplama ──────────────────────────────────────────────
        var timeSelector = hasTime && dateField is not null
            ? ReportBucketExpressions.Build<TRow>(dateField, bucket, context.TimeZoneOffset)
            : null;

        var limit = Math.Clamp(spec.Limit ?? context.Limit, 1, MaxRows);

        List<ReportAgg> rows;
        try
        {
            rows = await ExecuteAsync(query, categorical, timeSelector, measures, spec, limit, cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            // Çevrilemeyen bir birleşim (ör. desteklenmeyen tekil sayım) kullanıcıya
            // "rapor alınamadı" değil, ne yapabileceğini söyleyen bir cümleyle dönmeli.
            return ReportResult.Failure(
                "Bu kırılım veritabanında hesaplanamıyor. Kırılımı sadeleştirip tekrar deneyin.");
        }

        var truncated = rows.Count > limit;
        if (truncated) rows = rows.Take(limit).ToList();

        if (weekFold) rows = FoldWeeks(rows, measures, context.TimeZoneOffset);

        // ── Sonucun biçimlenmesi ────────────────────────────────────────────
        var columns = new List<ReportColumn>();
        if (hasTime)
            columns.Add(new ReportColumn(
                "period", ReportBuckets.Label(weekFold ? ReportBuckets.Week : bucket), ReportValueKind.Date, false));
        columns.AddRange(categorical.Select(d => new ReportColumn(d.Key, d.Label, d.Kind, false)));
        columns.AddRange(measures.Select(m => new ReportColumn(m.Key, m.Label, m.Kind, true)));

        var data = rows.Select(row =>
        {
            var values = new List<object?>(columns.Count);
            if (hasTime) values.Add(row.T);
            // Etiketleme kırılımdan sonra: ülke kodunu SQL'de çevirmek her GROUP BY'ı
            // elli dallı bir CASE'e döndürürdü (bkz. CountryAliases.Label).
            if (categorical.Count > 0) values.Add(categorical[0].Display?.Invoke(row.S1) ?? row.S1);
            if (categorical.Count > 1) values.Add(categorical[1].Display?.Invoke(row.S2) ?? row.S2);
            for (var i = 0; i < measures.Count; i++)
                values.Add(i switch { 0 => row.M1, 1 => row.M2, 2 => row.M3, _ => row.M4 });
            return (IReadOnlyList<object?>)values;
        }).ToList();

        var notes = new List<string>();
        if (weekDowngraded)
            notes.Add("Haftalık kırılım bu ölçülerle hesaplanamadığı için günlük gösteriliyor.");
        if (truncated)
            notes.Add($"Sonuç {limit} satırla sınırlandı.");

        return new ReportResult(
            Success: true,
            Dataset: dataset.Key,
            Title: dataset.Label,
            Columns: columns,
            Rows: data,
            Chart: ReportCharts.Normalize(spec.Chart),
            Summary: notes.Count > 0 ? string.Join(" ", notes) : null,
            Truncated: truncated);
    }

    /// <summary>Grupla, yansıt, sırala, getir.</summary>
    private static async Task<List<ReportAgg>> ExecuteAsync<TRow>(
        IQueryable<TRow> query,
        IReadOnlyList<ReportDimensionDef> categorical,
        LambdaExpression? timeSelector,
        IReadOnlyList<ReportMeasureDef> measures,
        ReportSpec spec,
        int limit,
        CancellationToken cancellationToken)
    {
        var rowParameter = Expression.Parameter(typeof(TRow), "row");

        var slots = new List<(string Member, Expression Body)>();
        for (var i = 0; i < categorical.Count; i++)
            slots.Add((i == 0 ? "A" : "B", Rebind(categorical[i].Selector, rowParameter)));
        if (timeSelector is not null)
            slots.Add(("T", Rebind(timeSelector, rowParameter)));

        Type keyType;
        LambdaExpression keySelector;

        if (slots.Count == 0)
        {
            // Kırılımsız sorgu: tek gruba indirgemek için sabit anahtar. Anonim tipte sabit
            // yuva kullanmak yerine int seçildi — sağlayıcı sabit GROUP BY'ı farklı ele alabiliyor.
            keyType = typeof(int);
            keySelector = Expression.Lambda(Expression.Constant(1), rowParameter);
        }
        else
        {
            keyType = (categorical.Count, timeSelector is not null) switch
            {
                (1, false) => KeyS,
                (2, false) => KeySS,
                (0, true) => KeyT,
                (1, true) => KeyST,
                _ => KeySST,
            };

            var properties = keyType.GetProperties();
            var arguments = properties.Select(p => slots.First(s => s.Member == p.Name).Body).ToArray();
            keySelector = Expression.Lambda(
                Expression.New(keyType.GetConstructors()[0], arguments, properties.Cast<MemberInfo>()),
                rowParameter);
        }

        var groupType = typeof(IGrouping<,>).MakeGenericType(keyType, typeof(TRow));
        var groupParameter = Expression.Parameter(groupType, "g");

        var bindings = new List<MemberBinding>();
        if (keyType != typeof(int))
        {
            var key = Expression.Property(groupParameter, "Key");
            if (categorical.Count > 0) bindings.Add(Bind(nameof(ReportAgg.S1), Expression.Property(key, "A")));
            if (categorical.Count > 1) bindings.Add(Bind(nameof(ReportAgg.S2), Expression.Property(key, "B")));
            if (timeSelector is not null) bindings.Add(Bind(nameof(ReportAgg.T), Expression.Property(key, "T")));
        }

        for (var i = 0; i < measures.Count; i++)
        {
            var slot = i switch { 0 => nameof(ReportAgg.M1), 1 => nameof(ReportAgg.M2), 2 => nameof(ReportAgg.M3), _ => nameof(ReportAgg.M4) };
            bindings.Add(Bind(slot, ReportAggregates.Build<TRow>(measures[i], groupParameter)));
        }

        var projection = Expression.Lambda(
            Expression.MemberInit(Expression.New(typeof(ReportAgg)), bindings), groupParameter);

        var grouped = QueryableGroupBy.MakeGenericMethod(typeof(TRow), keyType)
            .Invoke(null, [query, keySelector])!;
        var projected = (IQueryable<ReportAgg>)QueryableSelect.MakeGenericMethod(groupType, typeof(ReportAgg))
            .Invoke(null, [grouped, projection])!;

        var sorted = ApplySort(projected, categorical, timeSelector is not null, measures, spec);

        // Bir fazlası isteniyor: kesme olup olmadığı ancak sınırın ötesinde satır varsa anlaşılır.
        return await sorted.Take(limit + 1).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Sıralama. Varsayılan, zaman ekseni varsa kronolojik; yoksa ilk ölçüye göre azalan —
    /// "en çok hangisi" sorusu, kırılımlı raporların çoğunun asıl sorusudur.
    /// </summary>
    private static IQueryable<ReportAgg> ApplySort(
        IQueryable<ReportAgg> query,
        IReadOnlyList<ReportDimensionDef> categorical,
        bool hasTime,
        IReadOnlyList<ReportMeasureDef> measures,
        ReportSpec spec)
    {
        var slot = ResolveSortSlot(categorical, hasTime, measures, spec);
        var desc = (spec.SortBy is not null || !hasTime) && spec.Desc;

        return slot switch
        {
            "S1" => desc ? query.OrderByDescending(a => a.S1) : query.OrderBy(a => a.S1),
            "S2" => desc ? query.OrderByDescending(a => a.S2) : query.OrderBy(a => a.S2),
            "T" => desc ? query.OrderByDescending(a => a.T) : query.OrderBy(a => a.T),
            "M2" => desc ? query.OrderByDescending(a => a.M2) : query.OrderBy(a => a.M2),
            "M3" => desc ? query.OrderByDescending(a => a.M3) : query.OrderBy(a => a.M3),
            "M4" => desc ? query.OrderByDescending(a => a.M4) : query.OrderBy(a => a.M4),
            _ => desc ? query.OrderByDescending(a => a.M1) : query.OrderBy(a => a.M1),
        };
    }

    private static string ResolveSortSlot(
        IReadOnlyList<ReportDimensionDef> categorical, bool hasTime,
        IReadOnlyList<ReportMeasureDef> measures, ReportSpec spec)
    {
        if (spec.SortBy is { Length: > 0 } sortBy)
        {
            var measureIndex = measures.ToList().FindIndex(m => string.Equals(m.Key, sortBy, StringComparison.OrdinalIgnoreCase));
            if (measureIndex >= 0) return $"M{measureIndex + 1}";

            var dimensionIndex = categorical.ToList().FindIndex(d => string.Equals(d.Key, sortBy, StringComparison.OrdinalIgnoreCase));
            if (dimensionIndex >= 0) return dimensionIndex == 0 ? "S1" : "S2";

            if (hasTime && (sortBy is "period" or "time" or "date")) return "T";
        }

        return hasTime ? "T" : "M1";
    }

    /// <summary>
    /// Günlük satırları haftalara katlar (pazartesi başlangıçlı).
    ///
    /// <para>Sapma geri alınıp yeniden uygulanmıyor: gün kutusu zaten şirket saatine göre
    /// hesaplandığı için haftanın günü de o takvimde doğru.</para>
    /// </summary>
    private static List<ReportAgg> FoldWeeks(
        List<ReportAgg> rows, IReadOnlyList<ReportMeasureDef> measures, TimeSpan offset)
    {
        static DateTime WeekStart(DateTime day) =>
            day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7));

        return rows
            .Where(r => r.T is not null)
            .GroupBy(r => (Week: WeekStart(r.T!.Value), r.S1, r.S2))
            .Select(g =>
            {
                var folded = new ReportAgg { T = g.Key.Week, S1 = g.Key.S1, S2 = g.Key.S2 };
                for (var i = 0; i < measures.Count; i++)
                {
                    var values = g.Select(r => i switch { 0 => r.M1, 1 => r.M2, 2 => r.M3, _ => r.M4 })
                        .Where(v => v is not null)
                        .Select(v => v!.Value)
                        .ToList();

                    decimal? value = values.Count == 0 ? null : measures[i].Aggregate switch
                    {
                        ReportAggregate.Min => values.Min(),
                        ReportAggregate.Max => values.Max(),
                        _ => values.Sum(),
                    };

                    switch (i)
                    {
                        case 0: folded.M1 = value; break;
                        case 1: folded.M2 = value; break;
                        case 2: folded.M3 = value; break;
                        default: folded.M4 = value; break;
                    }
                }
                return folded;
            })
            .OrderBy(r => r.T)
            .ToList();
    }

    private static MemberBinding Bind(string member, Expression value) =>
        Expression.Bind(typeof(ReportAgg).GetProperty(member)!, value);

    /// <summary>Lambda gövdesini yeni bir parametreye bağlar — boyut ve ölçü ifadeleri tek ağaçta buluşsun.</summary>
    internal static Expression Rebind(LambdaExpression lambda, Expression replacement) =>
        new ParameterRebinder(lambda.Parameters[0], replacement).Visit(lambda.Body)!;

    private sealed class ParameterRebinder(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }

    private static readonly MethodInfo QueryableGroupBy = typeof(Queryable).GetMethods()
        .First(m => m.Name == nameof(Queryable.GroupBy)
                    && m.GetGenericArguments().Length == 2
                    && m.GetParameters().Length == 2);

    private static readonly MethodInfo QueryableSelect = typeof(Queryable).GetMethods()
        .First(m => m.Name == nameof(Queryable.Select)
                    && m.GetParameters().Length == 2
                    && m.GetParameters()[1].ParameterType.GetGenericArguments()[0].GetGenericArguments().Length == 2);
}
